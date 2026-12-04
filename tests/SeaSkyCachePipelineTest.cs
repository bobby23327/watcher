using Godot;
using System;
using System.Buffers.Binary;
using System.Reflection;
using System.Threading.Tasks;

public partial class SeaSkyCachePipelineTest : AsyncSceneTest
{
    private const float FrameSeconds = 1f / 60f;
    private const float InitialDuration = 0.25f;
    private const float ComparisonTolerance = 0.001f;
    private const float IrradianceTolerance = 0.005f;
    private const int ProjectionSide = 16;
    private const int RgbaHalfSize = 8;
    private static readonly Vector3 Anchor = new(-10, 3, 32);
    private readonly ShaderMaterial _reference = NewProbe();
    private readonly ShaderMaterial _staggered = NewProbe();
    private MaritimeLight _air;
    private SeaSkyReflection _atomic, _tiled;
    private ShaderMaterial _sky;
    private SubViewport _probeView;

    protected override async Task RunTest()
    {
        VerifyConstantIrradiance();
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "coefficients-only") >= 0)
        {
            Quit();
            return;
        }
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Sky cache validation requires Forward+.");
        SetUp();
        CheckLivePouch();
        await CheckKernelCoverage();
        await CheckFrozenTiles();
        await CheckOverlappingPublication();
        await CheckFlashCut();
        await CheckRepeatedInvalidations();
        await CheckCloudDescriptorSlotReuse();
        await CheckStationCapture();
        CheckSignalLifecycle();
        Quit();
    }

    private void SetUp()
    {
        _air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        Root.AddChild(_air);
        _sky = _air.Clouds;
        _sky.SetShaderParameter("mammatus_cover", 0f);
        _atomic = NewCache(_reference, SeaSkyReflection.ReflectionQuality.Immediate);
        _tiled = NewCache(_staggered, SeaSkyReflection.ReflectionQuality.StaggeredGgx);
        _probeView = new SubViewport { Size = new Vector2I(1, 1), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        _probeView.AddChild(new ColorRect { Size = _probeView.Size, Material = _staggered });
        Root.AddChild(_probeView);
    }

    private void CheckSignalLifecycle()
    {
        var shadows = new SeaCloudShadows { Name = "CloudShadowSignals" };
        Root.AddChild(shadows);
        var server = RenderingServer.Singleton;
        CheckReloadAndReentry(_air, (server, RenderingServer.SignalName.FramePreDraw, MaritimeLight.MethodName.PublishClouds));
        CheckReloadAndReentry(_tiled, (server, RenderingServer.SignalName.FramePostDraw, SeaSkyReflection.MethodName.OnFrameDrawn));
        if (_staggered.GetShaderParameter("sea_sky_bound").AsBool() || Atlas(_staggered) != null ||
            _staggered.GetShaderParameter("sea_sky_current_ggx").As<Texture2D>() != null)
            throw new InvalidOperationException("The detached sky cache left textures on the water material.");
        CheckReloadAndReentry(shadows,
            (server, RenderingServer.SignalName.FramePostDraw, SeaCloudShadows.MethodName.ReadIslandLight),
            (this, SignalName.NodeAdded, SeaCloudShadows.MethodName.OnNodeAdded),
            (this, SignalName.NodeRemoved, SeaCloudShadows.MethodName.OnNodeRemoved));
        shadows.QueueFree();
        GD.Print("Render signal lifecycle passed.");
    }

    private void CheckReloadAndReentry(Node node, params (GodotObject Source, StringName Signal, StringName Method)[] signals)
    {
        CheckConnections(node, signals, true);
        var listener = (ISerializationListener)node;
        listener.OnBeforeSerialize();
        CheckConnections(node, signals, false);
        listener.OnAfterDeserialize();
        CheckConnections(node, signals, true);
        Root.RemoveChild(node);
        CheckConnections(node, signals, false);
        Root.AddChild(node);
        CheckConnections(node, signals, true);
    }

    private static void CheckConnections(Node node, (GodotObject Source, StringName Signal, StringName Method)[] signals, bool connected)
    {
        foreach (var (source, signal, method) in signals)
            if (source.IsConnected(signal, new Callable(node, method)) != connected)
                throw new InvalidOperationException($"Unexpected connection state for {node.Name}.{method} on {signal}.");
    }

    private void CheckLivePouch()
    {
        var pass = new SeaSkyCapturePass(_sky, ProjectionSide);
        _sky.SetShaderParameter("mammatus_patch_count", 1);
        if (!pass.HasLiveInputs()) throw new InvalidOperationException("Local mammatus texture escaped atomic capture.");
        _sky.SetShaderParameter("mammatus_patch_count", 0);
    }

    private SeaSkyReflection NewCache(ShaderMaterial target, SeaSkyReflection.ReflectionQuality quality)
    {
        var cache = new SeaSkyReflection { Quality = quality };
        Root.AddChild(cache);
        cache.Bind(_sky, target);
        return cache;
    }

    private async Task CheckKernelCoverage()
    {
        using var step = Image.CreateEmpty(96, 1, false, Image.Format.Rgba8);
        step.FillRect(new Rect2I(48, 0, 48, 1), Colors.White);
        using var source = ImageTexture.CreateFromImage(step);
        var view = SeaSkyReflection.CreateFilterView("GgxStep", SeaSkyReflection.LoadFilterShader(), source,
            new Vector2I(48, 90), out _);
        Root.AddChild(view);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        float narrow = image.GetPixel(19, 24).R, wide = image.GetPixel(2, 87).R;
        view.QueueFree();
        GD.Print($"GGX across the sky step, narrow {narrow:F3}, wide {wide:F3}.");
        if (narrow < 0.03f || narrow > 0.17f || wide < 0.27f || wide > 0.44f)
            throw new InvalidOperationException("The GGX roughness levels did not broaden the sky footprint.");
    }

    private async Task CheckFrozenTiles()
    {
        Vector3 morning = new Vector3(0f, 0.355f, 0.935f).Normalized();
        Vector3 captured = new Vector3(0.04f, 0.355f, 0.935f).Normalized();
        SetSky(morning, 0f);
        Tick(morning, 0f, 0f);
        await CompleteCapture(morning, 0f);
        var before = Atlas(_staggered);
        SetSky(captured, 1f);
        Tick(captured, 1f, InitialDuration);
        Vector3 streaming = captured;
        for (int i = 0; i < 3; i++)
        {
            if (Atlas(_staggered) != before) throw new InvalidOperationException("Partial sky tiles reached the water.");
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            streaming = new Vector3(0.06f + i * 0.01f, 0.374f, 0.935f).Normalized();
            SetSky(streaming, 2f + i);
            _tiled.Update(Anchor, streaming, WeatherPreset.SeaBreeze, 2f + i, FrameSeconds);
        }
        await CompleteCapture(streaming, 4f);
        if (Atlas(_staggered) == before) throw new InvalidOperationException("Complete sky tiles were not published.");
        CompareAtlases("frozen tiles");
        CheckPrefilter();
        await CheckWaterSample();
    }

    private async Task CheckOverlappingPublication()
    {
        var sun = new Vector3(0.08f, 0.374f, 0.935f).Normalized();
        var previous = Atlas(_staggered);
        const float clock = 5f;
        SetSky(sun, clock);
        _sky.SetShaderParameter("mammatus_cover", 0.35f);
        _tiled.Update(Anchor, sun, WeatherPreset.SeaBreeze, clock, 0.15f);
        if (!_tiled.Capturing) throw new InvalidOperationException("The next sky update did not start during interpolation.");
        for (int frame = 0; frame < 3; frame++) await DrawStaggered(sun, clock);
        if (Atlas(_staggered) != previous || !_tiled.Capturing)
            throw new InvalidOperationException("The next complete sky interrupted an interpolating generation.");
        _tiled.Update(Anchor, sun, WeatherPreset.SeaBreeze, clock, InitialDuration);
        if (Atlas(_staggered) == previous || _tiled.Capturing)
            throw new InvalidOperationException("The waiting sky did not publish after interpolation.");
        _sky.SetShaderParameter("mammatus_cover", 0f);
    }

    private async Task DrawStaggered(Vector3 sun, float clock)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        _tiled.Update(Anchor, sun, WeatherPreset.SeaBreeze, clock, 0f);
    }

    private async Task CheckFlashCut()
    {
        Vector3 sun = new Vector3(0.05f, 0.355f, 0.935f).Normalized();
        _sky.SetShaderParameter("mammatus_cover", 0f);
        const float clock = 6f;
        SetSky(sun, clock);
        _tiled.Update(Anchor, sun, WeatherPreset.SeaBreeze, clock, InitialDuration);
        var previous = CheckCompletePublication(_staggered);
        _sky.SetShaderParameter("lightning", 0.7f);
        _sky.SetShaderParameter("lightning_cloud_km", new Vector3(0f, 2f, 3f));
        Tick(sun, clock, FrameSeconds);
        if (CheckCompletePublication(_staggered) != previous)
            throw new InvalidOperationException("A pending flash replaced the complete reflection.");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var flash = Atlas(_reference).GetImage();
        _sky.SetShaderParameter("lightning", 0f);
        await CheckShortFlashPublication(sun, clock, flash);
    }

    private async Task CheckShortFlashPublication(Vector3 sun, float clock, Image flash)
    {
        var previous = CheckCompletePublication(_staggered);
        const int flashDeadlineFrames = 9;
        int flashFrame = -1;
        for (int frame = 0; frame < 16; frame++)
        {
            _tiled.Update(Anchor, sun, WeatherPreset.SeaBreeze, clock, FrameSeconds);
            var current = CheckCompletePublication(_staggered);
            if (current != previous)
            {
                using var image = current.GetImage();
                if (AtlasDifference(flash, image) <= ComparisonTolerance) flashFrame = frame;
                else if (flashFrame >= 0 && !_tiled.Capturing)
                {
                    GD.Print($"One-frame flash published after {flashFrame + 1} draws, quiet after {frame + 1} draws.");
                    return;
                }
            }
            if (frame + 1 >= flashDeadlineFrames && flashFrame < 0) break;
            previous = current;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        throw new InvalidOperationException("The one-frame flash or its return to the quiet sky was lost.");
    }

    private async Task CheckRepeatedInvalidations()
    {
        Vector3 sun = new Vector3(0f, 0.355f, 0.935f).Normalized();
        SetSky(sun, 7f);
        var previous = CheckCompletePublication(_staggered);
        int publications = 0;
        for (int frame = 0; frame < 24; frame++)
        {
            _tiled.Invalidate();
            var eye = Anchor + Vector3.Right * (frame % 2 * 80);
            _tiled.Update(eye, sun, frame % 2 == 0 ? WeatherPreset.SeaBreeze : WeatherPreset.Squall, 7f, FrameSeconds);
            var current = CheckCompletePublication(_staggered);
            if (current != previous) publications++;
            previous = current;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        if (publications < 2 || publications > 8)
            throw new InvalidOperationException($"Expected bounded progress under continuous invalidation, got {publications} publications.");
        GD.Print($"Continuous invalidation published {publications} complete atlas pairs.");
    }

    private static Texture2D CheckCompletePublication(ShaderMaterial material)
    {
        if (!material.GetShaderParameter("sea_sky_bound").AsBool() ||
            !material.GetShaderParameter("sea_sky_current_filtered").AsBool() ||
            !material.GetShaderParameter("sea_sky_previous_filtered").AsBool())
            throw new InvalidOperationException("The water lost a complete sky and GGX pair.");
        return Atlas(material);
    }

    private async Task CheckCloudDescriptorSlotReuse()
    {
        var source = new CloudShaderSource();
        using var before = SolidTexture(Colors.Black);
        using var after = SolidTexture(Colors.White);
        var cascade = new SeaCloudShadows.CascadeSnapshot(before, after, SeaCloudShadows.NearDomainMeters, 0f, default, default, Vector2.Zero, Vector2.Zero);
        var shadow = new SeaCloudShadows.Snapshot(cascade, cascade, Vector2.Zero, true, false);
        var slot = new Rid[source.TextureCount];
        source.Capture(_sky, shadow, new float[source.ValueCount], slot);
        int earlier = TextureSlot(source, "sea_cloud_near_earlier");
        int later = TextureSlot(source, "sea_cloud_near_later");
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            try
            {
                CheckReusedWeatherBindings(source, slot, earlier, later);
                complete.SetResult();
            }
            catch (Exception failure) { complete.SetException(failure); }
        }));
        await complete.Task.WaitAsync(TimeSpan.FromSeconds(10));
        GD.Print("Cloud texture bindings follow reused publication slots with two live shadow RIDs.");
    }

    private static void CheckReusedWeatherBindings(CloudShaderSource source, Rid[] slot, int earlier, int later)
    {
        var method = typeof(CloudRenderGpu).GetMethod("TextureSet", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(nameof(CloudRenderGpu), "TextureSet");
        var gpu = new CloudRenderGpu(source, CloudShaderPrograms.Load(source), false, CloudRenderEffect.CameraFloats, source.ValueCount);
        try
        {
            Rid Bind() => (Rid)method.Invoke(gpu, [slot]);
            var original = Bind();
            (slot[earlier], slot[later]) = (slot[later], slot[earlier]);
            var swapped = Bind();
            var device = RenderingServer.GetRenderingDevice();
            if (!device.UniformSetIsValid(original) || !device.UniformSetIsValid(swapped) || original == swapped || Bind() != swapped)
                throw new InvalidOperationException("Reused cloud capture slot retained stale weather texture bindings.");
        }
        finally { gpu.Release(); }
    }

    private static ImageTexture SolidTexture(Color color)
    {
        using var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        image.Fill(color);
        return ImageTexture.CreateFromImage(image);
    }

    private static int TextureSlot(CloudShaderSource source, string name)
    {
        for (int i = 0; i < source.TextureCount; i++)
            if (source.TextureName(i) == name) return i;
        throw new InvalidOperationException($"Missing cloud sampler {name}.");
    }

    private async Task CompleteCapture(Vector3 sun, float clock)
    {
        for (int frame = 0; frame < 8 && _tiled.Capturing; frame++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            _tiled.Update(Anchor, sun, WeatherPreset.SeaBreeze, clock, FrameSeconds);
        }
        if (_tiled.Capturing) throw new TimeoutException("Sky texture generation did not complete.");
    }

    private void CompareAtlases(string description)
    {
        using var expected = Atlas(_reference).GetImage();
        using var actual = Atlas(_staggered).GetImage();
        float maxDifference = AtlasDifference(expected, actual);
        GD.Print($"Sky atlas ({description}) max channel difference {maxDifference:F6}.");
        if (!float.IsFinite(maxDifference) || maxDifference > ComparisonTolerance)
            throw new InvalidOperationException("Whole atlas does not match its frozen sky state.");
    }

    private static float AtlasDifference(Image expected, Image actual)
    {
        float maxDifference = 0f;
        for (int y = 0; y < expected.GetHeight(); y++)
        for (int x = 0; x < expected.GetWidth(); x++)
        {
            var a = expected.GetPixel(x, y);
            var b = actual.GetPixel(x, y);
            maxDifference = Mathf.Max(maxDifference, MaxDifference(a, b));
        }
        return maxDifference;
    }

    private void CheckPrefilter()
    {
        var texture = _staggered.GetShaderParameter("sea_sky_current_ggx").As<Texture2D>();
        using var image = texture.GetImage();
        foreach (var pixel in new Vector2I[] { new(20, 20), new(10, 64), new(4, 79), new(2, 87) })
        {
            var sample = image.GetPixel(pixel.X, pixel.Y);
            if (sample.A < 0.99f || !float.IsFinite(sample.R + sample.G + sample.B) || sample.Luminance <= 0f)
                throw new InvalidOperationException($"GGX sky roughness level at {pixel} was not rendered.");
        }
    }

    private async Task CheckWaterSample()
    {
        _staggered.SetShaderParameter("sea_sky_blend", 1f);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _probeView.GetTexture().GetImage();
        var sample = image.GetPixel(0, 0);
        if (!float.IsFinite(sample.R + sample.G + sample.B) || sample.Luminance <= 0f)
            throw new InvalidOperationException("Water did not sample the published roughness map.");
    }

    private async Task CheckStationCapture()
    {
        var irradiance = new SkyDiffuseIrradiance();
        Root.AddChild(irradiance);
        irradiance.Bind(_sky, Anchor);
        for (int frame = 0; frame < 60 && !irradiance.HasSample; frame++)
        {
            irradiance.Update(FrameSeconds);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        if (!irradiance.HasSample || !irradiance.Coefficients.Mean.IsFinite() || irradiance.Coefficients.Mean.Length() <= 0f)
            throw new InvalidOperationException("The fixed station did not receive finite sky irradiance.");
        GD.Print($"Station sky L1 upward {irradiance.Coefficients.At(Vector3.Up)}.");
    }

    private void Tick(Vector3 sun, float clock, float elapsed)
    {
        _atomic.Update(Anchor, sun, WeatherPreset.SeaBreeze, clock, elapsed);
        _tiled.Update(Anchor, sun, WeatherPreset.SeaBreeze, clock, elapsed);
    }

    private void SetSky(Vector3 direction, float clock)
    {
        _sky.SetShaderParameter("solar_direction", direction);
        _sky.SetShaderParameter("cloud_clock", clock);
    }

    private static Texture2D Atlas(ShaderMaterial material) => material.GetShaderParameter("sea_sky_current").As<Texture2D>();

    private static float MaxDifference(Color a, Color b) =>
        Mathf.Max(Mathf.Abs(a.R - b.R), Mathf.Max(Mathf.Abs(a.G - b.G), Mathf.Abs(a.B - b.B)));

    private static void VerifyConstantIrradiance()
    {
        var pixels = new byte[ProjectionSide * ProjectionSide * RgbaHalfSize];
        ushort white = BitConverter.HalfToUInt16Bits((Half)1f);
        for (int i = 0; i < pixels.Length; i += sizeof(ushort))
            BinaryPrimitives.WriteUInt16LittleEndian(pixels.AsSpan(i), white);
        var diffuse = SkyDiffuseCoefficients.Project(pixels, ProjectionSide);
        float top = diffuse.At(Vector3.Up).X, side = diffuse.At(Vector3.Right).X, bottom = diffuse.At(Vector3.Down).X;
        GD.Print($"White upper hemisphere L1 top {top:F5}, side {side:F5}, bottom {bottom:F5}.");
        if (Mathf.Abs(top - 1f) > IrradianceTolerance || Mathf.Abs(side - 0.5f) > IrradianceTolerance
            || bottom > IrradianceTolerance)
            throw new InvalidOperationException("Sky irradiance failed its analytic hemisphere reference.");
    }

    private static ShaderMaterial NewProbe() => new()
    {
        Shader = new Shader { Code = """
            shader_type canvas_item;
            #include "res://world/weather/horizon_light.gdshaderinc"
            #include "res://world/weather/sea_sky_reflection.gdshaderinc"
            void fragment() {
                COLOR = vec4(sea_sky_radiance(vec3(0.0, 1.0, 0.0), 0.45, 0.0, 0.0), 1.0);
            }
            """ }
    };
}
