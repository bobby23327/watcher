using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

public partial class RainCoverParity : AsyncSceneTest
{
    private const int Side = 256;
    private const float Span = 64, Near = 0.1f, Far = 144;
    private static readonly Vector3 MaterialSite = new(97, 82, 91);
    private static readonly Vector3 DoorEye = new(0, 23.45f, 5);
    private static readonly Vector2 DoorWind = new(0, -40);
    private readonly PrecipitationDepthEffect _referenceDepth = new();
    private WatchStation _station;
    private LayeredRain _rain;
    private MeshInstance3D _cliff;
    private ShaderMaterial _receiver;
    private SubViewport _reference;
    private Camera3D _capture;
    private readonly Dictionary<Light3D, uint> _illuminationMasks = new();
    private bool _depthOnly;
    private uint _particleLayer;
    private MeshInstance3D _solid, _cutout;
    private uint _originalSolid, _originalCutout;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Forward+ depth readback is required.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(320, 180);
        Root.AddChild(new Camera3D { CullMask = 0, Current = true });
        _depthOnly = Array.IndexOf(OS.GetCmdlineUserArgs(), "--depth-only") >= 0;
        LoadFormerStation();
        CreateReference();
        try
        {
            await VerifyPose();
            _station.GlobalTransform = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(53)), new Vector3(94, 7, -119));
            await VerifyPose();
            await ToSignal(this, SignalName.ProcessFrame);
            if (!_depthOnly) VerifyLayerOwnership();
        }
        finally
        {
            await ReleaseFixture();
        }
        GD.Print("Former WATCH rain cover passed against the opaque scene depth before and after a station transform.");
        Root.TreeExiting += () => GD.Print("Rain quality test root leaving the scene tree.");
        Quit();
        GD.Print("Rain quality test requested normal exit.");
    }

    private async Task VerifyPose()
    {
        await VerifyTowerAndCliff();
        await VerifyDoor();
        await VerifyMaterialClasses();
    }

    private async Task ReleaseFixture()
    {
        await ToSignal(this, SignalName.ProcessFrame);
        _reference.QueueFree();
        await ToSignal(_reference, Node.SignalName.TreeExited);
        _referenceDepth.Release();
        foreach (AudioStreamPlayer3D voice in _station.FindChildren("*", "AudioStreamPlayer3D", true, false)) voice.Stop();
        foreach (AudioStreamPlayer bed in _station.FindChildren("*", "AudioStreamPlayer", true, false)) bed.Stop();
        _station.QueueFree();
        await ToSignal(_station, Node.SignalName.TreeExited);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        // Fixed render frames can finish before Godot's real-time audio mixer retires Ogg decoders.
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        _referenceDepth.Depth.Dispose();
        _referenceDepth.Dispose();
        _illuminationMasks.Clear();
        _receiver = null;
        _rain = null;
        _station = null;
        _cliff = _solid = _cutout = null;
        _capture = null;
        _reference = null;
        GD.Print("Rain depth reference and station left the scene tree; draining render-device references.");
        // Release scene-owned wrappers while their render device can still service finalizers.
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private void LoadFormerStation()
    {
        _station = FormerWatchStation.Create();
        var island = _station.Coast.Island
            ?? throw new InvalidOperationException("The former WATCH fixture requires an island.");
        _cliff = island.GetNodeOrNull<MeshInstance3D>("ColumnarBasalt")
            ?? throw new InvalidOperationException("The former WATCH fixture requires its columnar basalt mesh.");
        var glass = _station.Coast.LanternGlass?.MaterialOverride
            ?? throw new InvalidOperationException("The former WATCH fixture requires a lantern glazing material override.");
        AddMaterialProbe(island, glass);
        _station.ProcessMode = Node.ProcessModeEnum.Disabled;
        Root.AddChild(_station);
        foreach (Light3D light in _station.FindChildren("*", "Light3D", true, false))
            _illuminationMasks.Add(light, light.LightCullMask);
        _rain = _station.Ocean?.Rain ?? throw new InvalidOperationException("The former WATCH rain system did not initialize.");
        _rain.SetRainRate(100);
        if (_rain.DrawPass1 is not PrimitiveMesh { Material: ShaderMaterial receiver })
            throw new InvalidOperationException("The main rain draw pass requires a shader material.");
        _receiver = receiver;
    }

    private void CreateReference()
    {
        _referenceDepth.Initialize();
        _reference = new SubViewport { Size = new Vector2I(Side, Side), World3D = _station.GetWorld3D(),
            DebugDraw = Viewport.DebugDrawEnum.Unshaded, PositionalShadowAtlasSize = 0,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        _capture = new Camera3D { CullMask = 1 | (1u << 17), PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off,
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color },
            Compositor = new Compositor { CompositorEffects = [_referenceDepth] } };
        _capture.SetOrthogonal(Span, Near, Far);
        _reference.AddChild(_capture);
        Root.AddChild(_reference);
    }

    private void AddMaterialProbe(Node3D island, Material glass)
    {
        var holder = new Node3D { Name = "RainCoverMaterialProbe", Position = MaterialSite };
        island.AddChild(holder);
        _solid = Card(holder, -6, new StandardMaterial3D());
        _originalSolid = _solid.Layers;
        Card(holder, -2, glass);
        _particleLayer = _station.GetNode<GpuParticles3D>("Weather/Rain/NearDrops").Layers;
        var opaque = new PlaneMesh { Size = Vector2.One * 3, Material = new StandardMaterial3D() };
        holder.AddChild(new GpuParticles3D { Position = Vector3.Right * 2, Layers = _particleLayer, Amount = 1, ProcessMode = Node.ProcessModeEnum.Always,
            Lifetime = 60, Preprocess = 1, LocalCoords = true, DrawPass1 = opaque,
            ProcessMaterial = new ParticleProcessMaterial { Gravity = Vector3.Zero }, Emitting = true });
        _cutout = Card(holder, 6, new ShaderMaterial { Shader = new Shader { Code = """
            shader_type spatial;
            render_mode cull_disabled;
            void fragment() { ALPHA = step(0.5, UV.x); ALPHA_SCISSOR_THRESHOLD = 0.5; }
            """ } });
        _originalCutout = _cutout.Layers;
    }

    private static MeshInstance3D Card(Node3D holder, float x, Material material)
    {
        var card = new MeshInstance3D { Position = Vector3.Right * x, Mesh = new PlaneMesh { Size = Vector2.One * 3 },
            MaterialOverride = material };
        holder.AddChild(card);
        return card;
    }

    private void VerifyLayerOwnership()
    {
        const uint stationary = 1u << 24, moving = 1u << 25, extra = 1u << 9;
        const uint capture = stationary | moving;
        Require((_solid.Layers & ~capture) == _originalSolid && (_solid.Layers & capture) == stationary,
            "Static rain membership overwrote the original geometry layers.");
        foreach (var (light, originalMask) in _illuminationMasks)
        {
            Require((light.Layers & capture) == 0, $"{light.Name} is visible to the rain camera.");
            Require(light.LightCullMask == originalMask, $"Rain capture altered the illumination mask of {light.Name}.");
        }
        _solid.Layers |= extra;
        _cutout.Layers |= extra;
        var holder = _solid.GetParent();
        holder.RemoveChild(_solid);
        Require(_solid.Layers == (_originalSolid | extra), "Removing a registered blocker did not preserve its live ordinary layers.");
        _solid.Free();
        var weather = _rain.GetParent();
        weather.RemoveChild(_rain);
        Require(_cutout.Layers == (_originalCutout | extra), "Releasing rain capture failed to restore the remaining blockers.");
        _rain.Free();
    }

    private async Task VerifyTowerAndCliff()
    {
        using (var tower = await Sample("lantern eaves", new Vector3(0, 36, 0), Vector2.Zero))
        {
            AssertCover(tower, new Vector3(2.8f, 37.35f, 0), true, "under copper eaves");
            AssertCover(tower, new Vector3(5.4f, 37.35f, 0), false, "beside copper eaves");
        }
        using var coast = await Sample("headland", new Vector3(-15, 12, 24), new Vector2(18, -25));
        using var triangles = _cliff.Mesh.GenerateTriangleMesh();
        int samples = 0;
        for (int y = 32; y < Side - 32; y += 6)
        for (int x = 32; x < Side - 32; x += 6)
        {
            var hit = Surface(coast, triangles, x, y);
            if (hit.HasValue) samples++;
        }
        Require(samples >= 8, $"Only {samples} windward cliff columns matched the fixture basalt mesh.");
    }

    private Vector3? Surface(Snapshot map, TriangleMesh cliff, int x, int y)
    {
        float d = map.Reference.GetPixel(x, y).R;
        if (d <= 0) return null;
        var localRay = new Vector3(((x + 0.5f) / Side - 0.5f) * Span, (0.5f - (y + 0.5f) / Side) * Span, 0);
        var camera = map.View.AffineInverse();
        var ray = _cliff.ToLocal(camera * localRay);
        var end = _cliff.ToLocal(camera * (localRay + Vector3.Forward * Far));
        using var hit = cliff.IntersectSegment(ray, end);
        if (hit.Count == 0) return null;
        var point = _cliff.ToGlobal(hit["position"].AsVector3());
        var normal = hit["normal"].AsVector3();
        if (Mathf.Abs(normal.Y) > 0.75f || Mathf.Abs(Distance(map, point) - (Far - d * (Far - Near))) > 0.25f) return null;
        float candidate = map.Actual.GetPixel(x, y).R;
        Require(Mathf.Abs(candidate - d) * (Far - Near) <= 0.25f, $"A windward basalt face changed at {x},{y}.");
        return point;
    }

    private async Task VerifyDoor()
    {
        var door = _station.RequireFixture<PorchPressureDoor>("lighthouse_porch_door");
        door.Rotation = Vector3.Zero;
        using var closed = await Sample("closed door", DoorEye, DoorWind);
        door.Rotation = Vector3.Up * -1.35f;
        using var opened = await Sample("open door", DoorEye, DoorWind);
        var center = Pixel(closed, door.ToGlobal(Vector3.Up * 1.1f));
        CheckDoorDelta("opening", closed, opened, center);
        door.Hide();
        using var empty = await Sample("hidden door", DoorEye, DoorWind);
        CheckDoorDelta("hiding", opened, empty, center);
        door.Show();
        using var restored = await Sample("restored door", DoorEye, DoorWind);
        CheckDoorDelta("restoring", empty, restored, center);
    }

    private static void CheckDoorDelta(string action, Snapshot before, Snapshot after, Vector2I center)
    {
        int moved = 0, missed = 0;
        for (int y = center.Y - 14; y <= center.Y + 14; y++)
        for (int x = center.X - 14; x <= center.X + 14; x++)
        {
            float expected = before.Reference.GetPixel(x, y).R - after.Reference.GetPixel(x, y).R;
            if (Mathf.Abs(expected) * (Far - Near) <= 0.30f) continue;
            float actual = before.Actual.GetPixel(x, y).R - after.Actual.GetPixel(x, y).R;
            moved++;
            if (Mathf.Abs(expected - actual) * (Far - Near) > 0.25f) missed++;
        }
        GD.Print($"{action} changed {moved} door depth columns; {missed} missed.");
        Require(moved >= 4 && missed == 0, $"{action} did not update the actual door silhouette.");
    }

    private async Task VerifyMaterialClasses()
    {
        using var map = await Sample("material classes", MaterialSite, Vector2.Zero);
        var point = MaterialSite + Vector3.Down * 0.65f;
        AssertCover(map, point + Vector3.Left * 6, true, "opaque patch");
        AssertCover(map, point + Vector3.Left * 2, false, "lantern glass");
        AssertCover(map, point + Vector3.Right * 2, false, "weather particles");
        bool left = Covered(map, map.Reference, _station.ToGlobal(point + Vector3.Right * 5.25f));
        AssertCover(map, point + Vector3.Right * 5.25f, left, "cutout left");
        AssertCover(map, point + Vector3.Right * 6.75f, !left, "cutout right");
        _capture.CullMask |= _particleLayer;
        _reference.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var withWeather = _referenceDepth.Depth.GetImage();
        Require(Covered(map, withWeather, _station.ToGlobal(point + Vector3.Right * 2)),
            "The particle control must really cover the ray when the weather layer is explicitly included.");
        _capture.CullMask &= ~_particleLayer;
    }

    private async Task<Snapshot> Sample(string label, Vector3 localEye, Vector2 localWind)
    {
        var eye = _station.ToGlobal(localEye);
        var wind = _station.GlobalBasis * new Vector3(localWind.X, 0, localWind.Y);
        _rain.SetWind(new Vector2(wind.X, wind.Z));
        _rain.Follow(eye, 0);
        var direction = (wind - Vector3.Up * Weather.RainFallSpeed).Normalized();
        var pose = new Transform3D(Basis.LookingAt(direction, Vector3.Back), eye - direction * (Far * 0.5f));
        _capture.GlobalTransform = pose;
        _reference.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await WaitForCaptures(label);
        var domain = _receiver.GetShaderParameter("rain_capture").AsVector3();
        Require(domain.IsEqualApprox(new Vector3(1f / Span, Far, 1f / (Far - Near))), "Rain projection extent changed.");
        var view = _receiver.GetShaderParameter("rain_view").AsTransform3D();
        var expected = pose.AffineInverse();
        Require(view.Origin.DistanceTo(expected.Origin) < 0.002f && view.Basis.IsEqualApprox(expected.Basis),
            $"Precipitation capture drifted at {label}: actual {view}, expected {expected}.");
        var depth = _receiver.GetShaderParameter("precipitation_depth").As<Texture2D>();
        var map = new Snapshot(_referenceDepth.Depth.GetImage(), depth.GetImage(), view);
        Compare(label, map);
        return map;
    }

    private async Task WaitForCaptures(string label)
    {
        int nativeShadows = 0, rainShadows = 0;
        var field = _rain.GetNode<SubViewport>("PrecipitationDepth");
        var moving = _rain.GetNodeOrNull<SubViewport>("PrecipitationMovingDepth");
        for (int i = 0; i < 4; i++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            nativeShadows = Math.Max(nativeShadows, ShadowDraws(_reference));
            rainShadows = Math.Max(rainShadows, ShadowDraws(field) + (moving == null ? 0 : ShadowDraws(moving)));
        }
        GD.Print($"{label} shadow draws: regular layers {nativeShadows}, precipitation layers {rainShadows}.");
        Require(_depthOnly || rainShadows == 0, "A light issued shadow draws into a precipitation capture.");
    }

    private static int ShadowDraws(SubViewport viewport) =>
        viewport.GetRenderInfo(Viewport.RenderInfoType.Shadow, Viewport.RenderInfo.DrawCallsInFrame);

    private static void Compare(string label, Snapshot map)
    {
        var extent = Vector2I.One * Side;
        Require(map.Actual.GetSize() == extent && map.Reference.GetSize() == extent, "Rain depth lost its 256² sampling grid.");
        Require(map.Actual.GetFormat() == Image.Format.Rh && map.Reference.GetFormat() == Image.Format.Rh,
            "Rain depth must retain its half-float precision.");
        int occupied = 0, silhouette = 0, mismatch = 0, different = 0;
        float maximum = 0;
        var actual = MemoryMarshal.Cast<byte, Half>(map.Actual.GetData());
        var reference = MemoryMarshal.Cast<byte, Half>(map.Reference.GetData());
        for (int i = 0; i < actual.Length; i++)
        {
            float a = (float)actual[i], b = (float)reference[i];
            if (b > 0) occupied++;
            if ((a > 0) != (b > 0)) silhouette++;
            float distance = Mathf.Abs(a - b) * (Far - Near);
            if (distance > 0) different++;
            if (distance > 0.25f) mismatch++;
            maximum = Mathf.Max(maximum, distance);
        }
        GD.Print($"{label}: {occupied} blocker pixels, {silhouette} silhouette differences, {different} unequal R16F values, " +
            $"{mismatch} differences > 0.25 m, maximum {maximum:F3} m.");
        int edgeAllowance = Math.Max(2, occupied / 1000);
        Require(silhouette <= edgeAllowance && mismatch <= edgeAllowance, $"Large {label} blocker-depth discrepancy.");
    }

    private sealed record Snapshot(Image Reference, Image Actual, Transform3D View) : IDisposable
    {
        public void Dispose() { Reference.Dispose(); Actual.Dispose(); }
    }

    private static float Distance(Snapshot map, Vector3 point) => -(map.View * point).Z;

    private static Vector2I Pixel(Snapshot map, Vector3 world)
    {
        var local = map.View * world;
        return (Vector2I)((new Vector2(local.X, -local.Y) / Span + Vector2.One * 0.5f) * Side);
    }

    private static bool Covered(Snapshot map, Image depth, Vector3 world)
    {
        Vector2I pixel = Pixel(map, world);
        float roof = Far - depth.GetPixelv(pixel).R * (Far - Near);
        return Distance(map, world) > roof + 0.20f;
    }

    private void AssertCover(Snapshot map, Vector3 local, bool covered, string name)
    {
        var point = _station.ToGlobal(local);
        Require(Covered(map, map.Reference, point) == covered, $"The reference no longer exercises {name}.");
        Require(Covered(map, map.Actual, point) == covered, $"Incorrect rain exposure at {name}.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
