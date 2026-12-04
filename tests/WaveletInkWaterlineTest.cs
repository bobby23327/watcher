using Godot;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public partial class WaveletInkWaterlineTest : AsyncSceneTest
{
    private const string Ink = "wavelet_ink_strength";
    private const int Pixels = 224;
    private const uint WaterLayer = 1u << 20;
    private const float WaveTime = 31.375f, NearHeight = 8f, FarHeight = 52f;
    private static readonly Vector2 Chart = new(512f, 820f), OriginShift = new(1024f, -512f);
    private static readonly Vector2 Wind = new Vector2(0.81f, -0.586f).Normalized() * 11f;
    private readonly SubViewport _view = new() { Size = new(Pixels, Pixels), OwnWorld3D = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
    private readonly Camera3D _eye = new() { Projection = Camera3D.ProjectionType.Orthogonal, Size = 9f,
        Near = 0.1f, Far = 82f, CullMask = WaterLayer, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
    private readonly Node3D _station = new() { PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
    private readonly DirectionalLight3D _sun = new() { RotationDegrees = new(-38f, 128f, 0f), LightCullMask = WaterLayer };
    private readonly SubViewport _readback = new() { Size = new(Pixels, Pixels), Disable3D = true, UseHdr2D = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
    private readonly ShaderMaterial _reader = new();
    private ShoreStormTimingDepth _depth;
    private Ocean _sea;
    private ShaderMaterial _water;
    private float _inkStrength, _maxWaterlineError;
    private readonly record struct Capture(byte[] Rgb, float[] Waterline);
    private readonly record struct Pair(short[] Delta, float[] Waterline);

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("The ink/waterline probe requires Forward+.");
        BuildView();
        try { await CheckStates(); }
        finally
        {
            _reader.SetShaderParameter("water_depth", default(Variant));
            _depth.Release();
            _readback.QueueFree();
            _view.QueueFree();
        }
        Quit();
    }

    private async Task CheckStates()
    {
        LoadSea(true);
        var original = await InkPair(true);
        _station.Position -= new Vector3(OriginShift.X, 0, OriginShift.Y);
        SetEye(NearHeight, OriginShift);
        _sea.SetVoyageOrigin(OriginShift);
        _sea._Process(0);
        var shifted = await InkPair(true);
        CheckRebase(original, shifted);
        _sea.SetAirVelocity(Vector2.Zero);
        _sea._Process(0);
        CheckSilent("zero wind", await InkPair(false));
        _sea.SetAirVelocity(Wind);
        SetEye(FarHeight, OriginShift);
        _sea._Process(0);
        CheckSilent("far camera", await InkPair(false));
        _sea.Free();
        _station.Position = Vector3.Zero;
        LoadSea(false);
        CheckSilent("disabled short bands", await InkPair(false));
        GD.Print($"Frozen four-band water: maximum CPU/GPU waterline error {_maxWaterlineError * 1000f:F3} mm.");
    }

    private void BuildView()
    {
        Root.AddChild(_view);
        _view.AddChild(_station);
        _view.AddChild(_eye);
        _view.AddChild(_sun);
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new(0.46f, 0.57f, 0.65f), AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new(0.74f, 0.81f, 0.88f) };
        _depth = new() { ExpectedSize = _view.Size, ExpectedTarget = RenderingServer.ViewportGetRenderTarget(_view.GetViewportRid()),
            EffectCallbackType = CompositorEffect.EffectCallbackTypeEnum.PostTransparent };
        _eye.Compositor = new Compositor { CompositorEffects = [_depth] };
        _eye.MakeCurrent();
        _reader.Shader = new Shader { Code = """
            shader_type canvas_item;
            render_mode unshaded, blend_disabled;
            uniform sampler2D water_depth : filter_nearest, repeat_disable;
            uniform vec2 orthographic_height;
            void fragment() { COLOR = vec4(orthographic_height.x + orthographic_height.y * textureLod(water_depth, UV, 0.0).r, 0.0, 0.0, 1.0); }
            """ };
        _readback.AddChild(new ColorRect { Size = _readback.Size, Material = _reader });
        Root.AddChild(_readback);
    }

    private void LoadSea(bool detail)
    {
        SetEye(NearHeight, Vector2.Zero);
        _sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        if (!detail)
        {
            _sea.WaveProfile = (SeaWaveProfile)_sea.WaveProfile.Duplicate();
            _sea.WaveProfile.ChopContribution = 0f;
            _sea.WaveProfile.RippleContribution = 0f;
        }
        _sea.Layers = WaterLayer;
        _station.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.SetSheltered(true);
        _sea.UpdateScattering(_sun, _eye.Environment);
        _sea.SetTideLevel(0f);
        _sea.SetSeaState(new Vector2(0.43f, 0f));
        _sea.SetAirVelocity(Wind);
        _sea._Process(60);
        _sea.RestoreVoyageWaveTime(WaveTime);
        _sea._Process(0);
        _water = (ShaderMaterial)_sea.MaterialOverride;
        float configured = _water.GetShaderParameter(Ink).AsSingle();
        _inkStrength = configured > 0f ? configured : 0.40f;
        if (detail) CheckInkTexture();
    }

    private void CheckInkTexture()
    {
        var texture = _water.GetShaderParameter("wavelet_ink_atlas").As<Texture2D>();
        Require(texture != null, "The sea must bind both watercolour pigments.");
        using var image = texture.GetImage();
        var format = image.GetFormat();
        Require(image.GetSize() == new Vector2I(1024, 512) && image.HasMipmaps(), "Expected four mipmapped pigment cells.");
        if (image.IsCompressed()) Require(image.Decompress() == Error.Ok, "Could not read the imported pigments.");
        image.Convert(Image.Format.Rgb8);
        var data = image.GetData();
        int dryOnly = 0, washOnly = 0;
        for (int i = 0; i < image.GetWidth() * image.GetHeight() * 3; i += 3)
        {
            if (data[i] >= 3 && data[i + 1] < 3) dryOnly++;
            if (data[i + 1] >= 3 && data[i] < 3) washOnly++;
        }
        Require(dryOnly > 0 && washOnly > 0, "The imported brush and wash channels must retain independent marks.");
        GD.Print($"Runtime pigment {format}, {image.GetMipmapCount()} mips, dry-only/wash-only texels {dryOnly}/{washOnly}.");
    }

    private void SetEye(float height, Vector2 origin)
    {
        _eye.Near = height - 4f;
        _eye.Far = height + 4f;
        _eye.Position = new(Chart.X - origin.X, height, Chart.Y - origin.Y);
        _eye.RotationDegrees = new(-90f, 0f, 0f);
        _eye.ResetPhysicsInterpolation();
    }

    private async Task<Pair> InkPair(bool readDepth)
    {
        var atlas = _water.GetShaderParameter("fft_sea_field").As<Texture2D>();
        var on = await CaptureWater(_inkStrength, readDepth);
        var off = await CaptureWater(0f, readDepth);
        Require(on.Waterline.AsSpan().SequenceEqual(off.Waterline),
            "Changing pigment moved the rendered waterline at the same chart points and wave phase.");
        Require(_sea.VoyageWaveSeconds == WaveTime && atlas == _water.GetShaderParameter("fft_sea_field").As<Texture2D>(),
            "The four-band snapshot advanced during the ink pair.");
        var difference = new short[on.Rgb.Length];
        for (int i = 0; i < difference.Length; i++) difference[i] = (short)(on.Rgb[i] - off.Rgb[i]);
        return new(difference, on.Waterline);
    }

    private async Task<Capture> CaptureWater(float strength, bool readDepth)
    {
        _water.SetShaderParameter(Ink, strength);
        await Draw();
        await Draw();
        using var picture = _view.GetTexture().GetImage();
        picture.Convert(Image.Format.Rgb8);
        return new(picture.GetData(), readDepth ? await ReadWaterline() : []);
    }

    private async Task<float[]> ReadWaterline()
    {
        int before = _depth.Publications;
        _depth.RequestSnapshot();
        int limit = (int)RenderingServer.GetRenderingDevice().GetFrameDelay() + 3;
        for (int i = 0; i < limit && _depth.Publications == before; i++) await Draw();
        Require(_depth.Publications == before + 1, "The production sea failed to publish its post-transparent depth.");
        _reader.SetShaderParameter("water_depth", _depth.Snapshot);
        _reader.SetShaderParameter("orthographic_height", new Vector2(_eye.GlobalPosition.Y - _eye.Far, _eye.Far - _eye.Near));
        await Draw();
        await Draw();
        using var image = _readback.GetTexture().GetImage();
        image.Convert(Image.Format.Rf);
        var measured = MemoryMarshal.Cast<byte, float>(image.GetData().AsSpan()).ToArray();
        for (int z = 0; z < 7; z++)
        for (int x = 0; x < 7; x++)
        {
            var pixel = new Vector2I(13 + 32 * x, 15 + 32 * z);
            float height = measured[pixel.Y * Pixels + pixel.X];
            var point = _eye.ProjectRayOrigin((Vector2)pixel + Vector2.One * 0.5f);
            // Gunwales and deck submersion query this same displaced triangle under the vertical ray.
            float error = Mathf.Abs(_sea.SampleRenderedHeight(new(point.X, point.Z)) - height);
            Require(float.IsFinite(error) && error < OceanWaterline.ToleranceMeters,
                $"GPU waterline differs from the CPU triangle by {error:F5} m at raster {pixel}.");
            _maxWaterlineError = Mathf.Max(_maxWaterlineError, error);
        }
        return measured;
    }

    private static void CheckRebase(Pair before, Pair after)
    {
        long original = 0, changed = 0;
        int active = 0;
        for (int i = 0; i < before.Delta.Length; i += 3)
        {
            int peak = 0;
            for (int channel = i; channel < i + 3; channel++)
            {
                original += Math.Abs(before.Delta[channel]);
                changed += Math.Abs(before.Delta[channel] - after.Delta[channel]);
                peak = Math.Max(peak, Math.Abs(before.Delta[channel]));
            }
            if (peak >= 2) active++;
        }
        float heightChange = 0f;
        for (int i = 0; i < before.Waterline.Length; i++)
            heightChange = Mathf.Max(heightChange, Mathf.Abs(before.Waterline[i] - after.Waterline[i]));
        GD.Print($"Ink origin shift: {active}/{Pixels * Pixels} pixels ≥2 codes, signed RGB change {changed}/{original}, waterline change {heightChange * 1000f:F3} mm.");
        Require(active >= 100 && changed <= 0.08 * original && heightChange <= 0.0015f,
            "The frozen pigment or the rendered surface moved away from its original chart position.");
    }

    private static void CheckSilent(string state, Pair pair)
    {
        int maximum = 0;
        foreach (int value in pair.Delta) maximum = Math.Max(maximum, Math.Abs(value));
        GD.Print($"Ink gate {state}: maximum on/off RGB change {maximum} codes.");
        Require(maximum == 0, $"Ink remained visible with {state}.");
    }

    private async Task Draw() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
