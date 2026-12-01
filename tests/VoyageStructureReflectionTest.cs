using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageStructureReflectionTest : AsyncSceneTest
{
    private const int ProbeCount = 5;
    private const float Tide = 0f;
    private const float MatchTolerance = 0.018f;
    private static readonly Color Sky = new(0.14f, 0.24f, 0.45f);
    private static readonly Vector3 Eye = new(0f, 8f, 36f);
    private static readonly Vector3 Look = new(0f, -2f, 0f);
    private static readonly Vector3 RebaseShift = new(-1024f, 0f, 2048f);
    private static readonly Vector3[] Targets = [new(-7f, 5f, 1f), new(7f, 5f, 1f), new(0f, 5f, 1f),
        new(-7f, -2f, 1f), new(0f, 12.5f, 1f)];
    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/voyage/obstacles/surface/voyage_structure_reflection.gdshaderinc"
        uniform vec3 sea_sky_fill;
        uniform vec3 sea_scatter_to_sun;
        uniform vec4 sea_scatter_irradiance;
        uniform vec3 sky;
        uniform vec3 points[5];
        uniform vec3 rays[5];
        void fragment() {
            int index = int(FRAGCOORD.x);
            COLOR = vec4(voyage_structure_reflected_radiance(sky, points[index], rays[index], 0.0), 1.0);
        }
        """;
    private readonly Node3D _anchor = new();
    private readonly Camera3D _observer = new();
    private readonly VoyageStructureReflection _reflection = new();
    private readonly ShaderMaterial _water = new() { Shader = new Shader { Code = ProbeShader } };
    private readonly SubViewport _probe = new()
    {
        Size = new(640, 360), Disable3D = true, UseHdr2D = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled
    };

    protected override async Task RunTest()
    {
        SetUp();
        var near = Fixture(StructureBuild.Near, redLeft: true);
        _anchor.AddChild(near);
        if (DisplayServer.GetName() == "headless")
        {
            _reflection.Present(_observer, _water, Tide, [near], 1f);
            Require(_reflection.GetChildCount() == 0, "Headless presentation allocated a capture.");
            GD.Print("Structure reflection skipped the headless capture.");
        }
        else
        {
            Require(RenderingServer.GetRenderingDevice() != null, "Reflection samples require Forward+.");
            await CheckFixture(near);
            near.Free();
            await CheckBakedMeshes();
            if (OS.GetCmdlineUserArgs().Contains("timing")) await MeasureCapture();
            GD.Print("Voyage structure reflection passed color, openings, tide, current-frame LOD, rebase, and retreat.");
        }
        _reflection.Clear(_water);
        Quit();
    }

    private void SetUp()
    {
        Root.AddChild(_anchor);
        Root.AddChild(_reflection);
        _probe.AddChild(_observer);
        _probe.AddChild(new ColorRect { Material = _water, Size = new Vector2(ProbeCount, 2f) });
        Root.AddChild(_probe);
        PlaceObserver(Eye, Look);
        _water.SetShaderParameter("sea_sky_fill", Vector3.One);
        _water.SetShaderParameter("sea_scatter_to_sun", Vector3.Zero);
        _water.SetShaderParameter("sea_scatter_irradiance", Vector4.Zero);
        _water.SetShaderParameter("sky", new Vector3(Sky.R, Sky.G, Sky.B));
    }

    private static Node3D Fixture(StructureBuild lod, bool redLeft)
    {
        var red = new StructureFinish(new Color(0.92f, 0.05f, 0.025f), 0f, 0f);
        var green = new StructureFinish(new Color(0.04f, 0.71f, 0.05f), 0f, 0f);
        var assembly = new StructureAssembly(lod);
        assembly.Part("West").Box(new(-7f, 3f, 0f), new(3f, 16f, 2f), redLeft ? red : green);
        assembly.Part("East").Box(new(7f, 3f, 0f), new(3f, 16f, 2f), redLeft ? green : red);
        assembly.Part("Deck").Box(new(0f, 12.5f, 0f), new(20f, 3f, 2f), red);
        return assembly.Visual(null);
    }

    private async Task CheckFixture(Node3D near)
    {
        using var original = await Sample(near, Vector3.Zero);
        Color red = original.GetPixel(0, 0), green = original.GetPixel(1, 0);
        GD.Print($"Reflection probes: west={red}, east={green}, opening={original.GetPixel(2, 0)}, immersed={original.GetPixel(3, 0)}.");
        Require(red.R > 0.30f && red.R > 4f * red.G, "The reflected west pillar lost its red pigment.");
        Require(green.G > 0.26f && green.G > 4f * green.R, "The reflected east pillar lost its green pigment.");
        RequireNear(original.GetPixel(2, 0), Sky, "The reflection filled an open passage.");
        RequireNear(original.GetPixel(3, 0), Sky, "The reflection included the submerged section.");
        using var originalCapture = CaptureView().GetTexture().GetImage();
        SaveEvidence(originalCapture, "open-passage");
        await CheckRebase(near, original);
        await CheckHandoff(near);
    }

    private async Task CheckRebase(Node3D near, Image original)
    {
        _anchor.Position = RebaseShift;
        _anchor.ResetPhysicsInterpolation();
        PlaceObserver(Eye + RebaseShift, Look + RebaseShift);
        if (_observer.GetCameraTransform().Origin != _observer.GlobalPosition)
        {
            using var pending = await Sample(near, RebaseShift);
            RequireNear(pending.GetPixel(0, 0), Sky, "A previous-origin render pose reused a stale reflection.");
        }
        await ToSignal(this, SignalName.ProcessFrame);
        using var shifted = await Sample(near, RebaseShift);
        using var raw = CaptureView().GetTexture().GetImage();
        SaveEvidence(raw, "rebased-passage");
        for (int i = 0; i < ProbeCount; i++)
            RequireNear(shifted.GetPixel(i, 0), original.GetPixel(i, 0), $"Reflection moved across chart rebase at probe {i}.");
    }

    private async Task CheckHandoff(Node3D near)
    {
        var proxy = Fixture(StructureBuild.Proxy, redLeft: false);
        _anchor.AddChild(proxy);
        near.Hide();
        using var swapped = await Sample(proxy, RebaseShift);
        Require(swapped.GetPixel(0, 0).G > 0.26f && swapped.GetPixel(1, 0).R > 0.30f, "LOD handoff presented stale geometry.");
        PlaceObserver(Eye + RebaseShift, Eye + RebaseShift + Vector3.Back);
        await ToSignal(this, SignalName.ProcessFrame);
        using var offscreen = await Sample(proxy, RebaseShift);
        RequireNear(offscreen.GetPixel(0, 0), Sky, "An offscreen reflection kept its previous projection.");
        Require(CaptureView().RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, "An offscreen reflection kept drawing.");
        proxy.Free();
        _anchor.Position = Vector3.Zero;
    }

    private async Task<Image> Sample(Node3D visual, Vector3 shift)
    {
        var points = new Vector3[ProbeCount];
        var rays = new Vector3[ProbeCount];
        var mirror = new Vector3(Eye.X, -Eye.Y, Eye.Z) + shift;
        for (int i = 0; i < ProbeCount; i++)
        {
            var displacement = Targets[i] + shift - mirror;
            points[i] = mirror + displacement * (-mirror.Y / displacement.Y);
            rays[i] = displacement.Normalized();
        }
        _water.SetShaderParameter("points", points);
        _water.SetShaderParameter("rays", rays);
        _reflection.Present(_observer, _water, Tide, [visual], 1f);
        _probe.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await FrameDrawn();
        return _probe.GetTexture().GetImage();
    }

    private async Task CheckBakedMeshes()
    {
        PlaceObserver(new Vector3(0f, 8f, 620f), Vector3.Zero);
        await ToSignal(this, SignalName.ProcessFrame);
        foreach (var kind in Enum.GetValues<VoyageObstacleKind>())
        {
            var item = new VoyageObstacle("reflection-test", kind, 0, Vector2.Zero, 0f, 0);
            if (!item.IsMegastructure) continue;
            await CheckBaked(item, proxy: true);
            await CheckBaked(item, proxy: false);
        }
        PlaceObserver(new Vector3(0f, 8f, 1500f), Vector3.Zero);
        await ToSignal(this, SignalName.ProcessFrame);
        var distant = Fixture(StructureBuild.Proxy, redLeft: true);
        _anchor.AddChild(distant);
        _reflection.Present(_observer, _water, Tide, [distant], 1f);
        Require(CaptureView().RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled, "A distant structure retained a capture.");
        distant.Free();
    }

    private async Task CheckBaked(VoyageObstacle obstacle, bool proxy)
    {
        var visual = VoyageStructureKit.CreateVisual(obstacle, proxy);
        _anchor.AddChild(visual);
        _reflection.Present(_observer, _water, Tide, [visual], 1f);
        await FrameDrawn();
        using var image = CaptureView().GetTexture().GetImage();
        var (pixels, peak) = Inspect(image);
        string label = $"{obstacle.Kind}-{(proxy ? "proxy" : "near")}";
        GD.Print($"{label} reflection at 620 m: {pixels} occupied samples, peak radiance {peak:F3}.");
        Require(pixels > 35 && peak > 0.04f, $"{label} lost its visible color reflection at the LOD handoff.");
        SaveEvidence(image, label);
        visual.Free();
    }

    private static (int Pixels, float Peak) Inspect(Image image)
    {
        int pixels = 0;
        float peak = 0f;
        for (int y = 0; y < image.GetHeight(); y += 3)
        for (int x = 0; x < image.GetWidth(); x += 3)
        {
            var c = image.GetPixel(x, y);
            if (c.A < 0.8f) continue;
            pixels++;
            peak = Mathf.Max(peak, Mathf.Max(c.R, Mathf.Max(c.G, c.B)));
        }
        return (pixels, peak);
    }

    private async Task MeasureCapture()
    {
        const int WarmupFrames = 28, TimedFrames = 64;
        var platform = new VoyageObstacle("reflection-timing", VoyageObstacleKind.Platform, 1, Vector2.Zero, 0f, 0);
        var visual = VoyageStructureKit.CreateVisual(platform, false);
        _anchor.AddChild(visual);
        PlaceObserver(new Vector3(0f, 7f, 110f), Vector3.Zero);
        await ToSignal(this, SignalName.ProcessFrame);
        Rid view = CaptureView().GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(view, true);
        var timings = new ViewportGpuTimestamps(RenderingServer.GetRenderingDevice(), view);
        Node3D[] active = [visual];
        for (int frame = 0; frame < WarmupFrames + TimedFrames; frame++)
        {
            _reflection.Present(_observer, _water, Tide, active, 1f);
            await FrameDrawn();
            if (frame >= WarmupFrames) timings.Poll();
        }
        RenderingServer.ForceSync();
        GD.Print($"320x180 platform reflection viewport GPU p50/p95/p99 ms {ViewportGpuTimestamps.Describe(timings.Read(TimedFrames))}");
        visual.Free();
    }

    private static void SaveEvidence(Image image, string label)
    {
        if (!OS.GetCmdlineUserArgs().Contains("capture")) return;
        string directory = ProjectSettings.GlobalizePath("res://.godot/reflection-fixture");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, label + ".exr");
        if (image.SaveExr(path) != Error.Ok) throw new IOException($"Could not write reflection evidence to {path}.");
    }

    private SubViewport CaptureView() => _reflection.GetNode<SubViewport>("StructureReflectionView");

    private void PlaceObserver(Vector3 position, Vector3 target)
    {
        _observer.LookAtFromPosition(position, target);
        _observer.ResetPhysicsInterpolation();
    }

    private async Task FrameDrawn() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static void RequireNear(Color actual, Color expected, string message)
    {
        var error = new Vector3(actual.R - expected.R, actual.G - expected.G, actual.B - expected.B).Abs();
        Require(Mathf.Max(error.X, Mathf.Max(error.Y, error.Z)) < MatchTolerance, $"{message} Got {actual}, expected {expected}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
