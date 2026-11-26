using Godot;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

// Compare both production shaders on identical, stationary geometry in the same viewport.
public partial class ParticleDrawParity : AsyncSceneTest
{
    private enum Effect { MiddleRain, NearRain, Spindrift, Shore, ShoreClose }
    private const int WarmFrames = 12, Samples = 24;
    private readonly Node3D _stage = new();
    private readonly Camera3D _eye = new();
    private GeometryInstance3D _geometry;
    private ShaderMaterial _before, _after;

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length != 2 || RenderingServer.GetRenderingDevice() == null)
            throw new ArgumentException("Pass the effect name and a reference shader resource on a graphics device.");
        var effect = Enum.Parse<Effect>(args[0]);
        SetStage(effect);
        _geometry = IsShore(effect) ? MakeShore() : MakeParticles(effect);
        _after = (ShaderMaterial)_geometry.MaterialOverride;
        if (effect is Effect.MiddleRain or Effect.NearRain) SetRainInputs(_after);
        _before = ReferenceMaterial(_after, args[1]);
        _geometry.MaterialOverride = _before;
        await DrawFrames(WarmFrames);
        _geometry.MaterialOverride = _after;
        await DrawFrames(WarmFrames);
        await CheckView("open");
        AddOccluder(effect);
        await CheckView("obstructed");
        _stage.QueueFree();
        await ToSignal(_stage, Node.SignalName.TreeExited);
        Quit();
    }

    private void SetStage(Effect effect)
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(960, 540);
        Root.Scaling3DScale = 1;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        Root.HdrOutputRequested = false;
        Root.UseTaa = false;
        Root.AddChild(_stage);
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.10f, 0.14f, 0.18f), AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = Colors.White, ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled };
        _stage.AddChild(_eye);
        _eye.Near = 0.05f;
        _eye.Fov = effect switch { Effect.ShoreClose => 17, Effect.Shore => 40, _ => 64 };
        if (IsShore(effect)) _eye.Position = new Vector3(0, 1.45f, 5.6f);
        _eye.MakeCurrent();
        _stage.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-32, -23, 0), LightEnergy = 0.8f });
    }

    private Surf MakeShore()
    {
        var surf = GD.Load<PackedScene>("res://world/weather/surf.tscn").Instantiate<Surf>();
        _stage.AddChild(surf);
        ShoreSprayEdges.ConfigureFrozenSheet(surf);
        return surf;
    }

    private static bool IsShore(Effect effect) => effect is Effect.Shore or Effect.ShoreClose;

    private static void SetRainInputs(ShaderMaterial material)
    {
        using var roof = Image.CreateEmpty(256, 256, false, Image.Format.Rh);
        roof.Fill(Colors.Black);
        roof.FillRect(new Rect2I(82, 104, 56, 64), Colors.White);
        material.SetShaderParameter("precipitation_depth", ImageTexture.CreateFromImage(roof));
        material.SetShaderParameter("rain_view", new Transform3D(Basis.Identity, Vector3.Forward * 72));
        material.SetShaderParameter("rain_capture", new Vector3(1f / 64, 144, 1f / 143.9f));
        var cylinders = new Vector4[16];
        var heights = new float[16];
        cylinders[0] = new Vector4(2, -6, -8, 3);
        cylinders[1] = new Vector4(-4, -7, -18, 4);
        heights[0] = 12;
        heights[1] = 8;
        material.SetShaderParameter("shelter_count", 2);
        material.SetShaderParameter("shelter_cylinders", cylinders);
        material.SetShaderParameter("shelter_heights", heights);
        material.SetShaderParameter("rain_slope", new Vector2(18f / 14, 0));
        material.SetShaderParameter("downpour", 0.4f);
        material.SetShaderParameter("band_seconds", 12.75f);
    }

    private MultiMeshInstance3D MakeParticles(Effect effect)
    {
        bool spray = effect == Effect.Spindrift;
        string scene = spray ? "spindrift" : "rain";
        var source = GD.Load<PackedScene>($"res://world/weather/{scene}.tscn").Instantiate<GpuParticles3D>();
        var emitter = effect == Effect.NearRain ? source.GetNode<GpuParticles3D>("NearDrops") : source;
        var mesh = (PrimitiveMesh)emitter.DrawPass1;
        var batch = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = spray,
            UseCustomData = spray, Mesh = mesh, CustomAabb = new Aabb(-100, -100, -80, 200, 200, 85), InstanceCount = emitter.Amount };
        var geometry = new MultiMeshInstance3D { Multimesh = batch, MaterialOverride = mesh.Material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        FillInstances(batch, effect);
        _stage.AddChild(geometry);
        source.Free();
        return geometry;
    }

    private static void FillInstances(MultiMesh batch, Effect effect)
    {
        using var random = new RandomNumberGenerator { Seed = 40352 };
        float reach = effect == Effect.NearRain ? 12 : 65;
        for (int i = 0; i < batch.InstanceCount; i++)
        {
            float depth = random.RandfRange(0.6f, reach);
            var center = new Vector3(random.RandfRange(-0.9f, 0.9f) * depth, random.RandfRange(-0.5f, 0.5f) * depth, -depth);
            var basis = new Basis(Vector3.Back, random.RandfRange(-0.65f, 0.65f));
            batch.SetInstanceTransform(i, new Transform3D(basis, center));
            if (effect != Effect.Spindrift) continue;
            batch.SetInstanceCustomData(i, new Color(0, 0, random.RandfRange(0.05f, 0.85f), i % 2 == 0 ? -0.81f : 0.65f));
            batch.SetInstanceColor(i, new Color(random.Randf(), 1, 1, i % 13 < 2 ? 1 : 0));
        }
    }

    private void AddOccluder(Effect effect)
    {
        var wall = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.8f, 3.5f, 0.06f) },
            Position = IsShore(effect) ? new Vector3(-0.6f, 1.3f, 2) : new Vector3(-0.7f, 0, -3.25f) };
        _stage.AddChild(wall);
        _eye.RotateZ(0.08f);
    }

    private static ShaderMaterial ReferenceMaterial(ShaderMaterial source, string path)
    {
        var reference = (ShaderMaterial)source.Duplicate();
        reference.Shader = GD.Load<Shader>(path) ?? throw new ArgumentException($"Missing reference shader {path}.");
        foreach (var entry in source.Shader.GetShaderUniformList())
        {
            var name = entry.AsGodotDictionary()["name"].AsStringName();
            var value = source.GetShaderParameter(name);
            if (value.VariantType != Variant.Type.Nil) reference.SetShaderParameter(name, value);
        }
        return reference;
    }

    private async Task<byte[]> Capture()
    {
        await DrawFrames(5);
        using var image = Root.GetTexture().GetImage();
        return image.GetData();
    }

    private async Task CheckView(string view)
    {
        await CheckPixels(view);
        GD.Print($"GPU_VIEW {view}");
        await Measure();
    }

    private async Task CheckPixels(string view)
    {
        _geometry.Hide();
        var blank = await Capture();
        _geometry.Show();
        _geometry.MaterialOverride = _before;
        var original = await Capture();
        _geometry.MaterialOverride = _after;
        var updated = await Capture();
        _geometry.MaterialOverride = _before;
        var repeated = await Capture();
        if (!original.AsSpan().SequenceEqual(repeated)) throw new InvalidOperationException($"Reference image changed between frozen draws in {view}.");
        if (original.Length != updated.Length || original.Length != blank.Length)
            throw new InvalidOperationException("Viewport output size or format changed.");
        int changed = 0, drawn = 0;
        for (int i = 0; i < original.Length; i++)
        {
            if (original[i] != updated[i]) changed++;
            if (original[i] != blank[i]) drawn++;
        }
        GD.Print($"PARITY {view} bytes={original.Length} drawn_bytes={drawn} different={changed}");
        if (changed != 0 || drawn == 0) throw new InvalidOperationException($"Particle draw parity failed for {view}.");
    }

    private async Task Measure()
    {
        var viewport = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);
        foreach (var version in new[] { _before, _after, _after, _before, _after, _before, _before, _after })
        {
            _geometry.MaterialOverride = version;
            await DrawFrames(WarmFrames);
            var times = new double[Samples];
            for (int i = 0; i < times.Length; i++)
            {
                await DrawFrames(1);
                times[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
            }
            if (times.Any(value => !double.IsFinite(value) || value <= 0)) throw new InvalidOperationException("Missing GPU timings.");
            string milliseconds = string.Join(",", times.Select(t => t.ToString("F4", CultureInfo.InvariantCulture)));
            GD.Print($"GPU {(version == _before ? "before" : "after")} ms={milliseconds}");
        }
    }

    private async Task DrawFrames(int frames)
    {
        for (int i = 0; i < frames; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
