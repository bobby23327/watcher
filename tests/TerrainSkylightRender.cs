using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class TerrainSkylightRender : AsyncSceneTest
{
    private const string Watch = "res://world/island/window_station/window_island.tscn";
    private const string Kittiwake = "res://world/voyage/island/kittiwake_chart.tres";
    private const string Captures = "res://.godot/skylight-verify";
    private const float DisplayCode = 1f / 255f;
    private readonly record struct Shot(string Name, Vector3 Eye, Vector3 Target);
    private readonly record struct Chart(MeshInstance3D Mesh, Vector4 Region);

    private Node3D _stage;
    private Camera3D _camera;
    private bool _capture;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Terrain skylight verification needs Forward+.");
        _capture = OS.GetCmdlineUserArgs().Contains("--capture");
        if (_capture && DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Captures)) != Error.Ok)
            throw new InvalidOperationException($"Cannot create {Captures}.");
        SetUpStage();
        await CheckWatch();
        await CheckKittiwake();
        _stage.Free();
        Quit();
    }

    private void SetUpStage()
    {
        DisplayServer.WindowRequestHdrOutput(false);
        Root.Size = new Vector2I(864, 486);
        Root.Scaling3DScale = 1f;
        _stage = new Node3D();
        Root.AddChild(_stage);
        var air = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color("#647480"),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = MaritimeLight.DayAmbient,
            AmbientLightEnergy = 1.1f,
        };
        _stage.AddChild(new WorldEnvironment { Environment = air });
        _camera = new Camera3D { Fov = 74f };
        _stage.AddChild(_camera);
        _camera.MakeCurrent();
    }

    private async Task CheckWatch()
    {
        var island = GD.Load<PackedScene>(Watch).Instantiate<Node3D>();
        _stage.AddChild(island);
        var charts = ReadCharts(island);
        await Compare(charts, new("cave", new(43, 1.25f, -115), new(28, 2.3f, -108)));
        float mouth = await Compare(charts, new("mouth-ground", new(43, 1.25f, -115), new(43.1f, -0.4f, -115.1f)));
        float inside = await Compare(charts, new("inside-ground", new(35, 1.25f, -111), new(35.1f, -0.4f, -111.1f)));
        float refuge = await Compare(charts, new("refuge-ground", new(27, 3.22f, -109), new(27.1f, 1.55f, -109.1f)));
        if (mouth - inside < 0.10f || inside - refuge < 0.05f || refuge < 0.26f)
            throw new InvalidOperationException("The cave must darken from the opening to a readable refuge.");
        float open = await Compare(charts, new("watch-open", new(88, 26, -62), new(88.1f, 24, -62.1f)));
        RequireOpen(open, "WATCH");
        island.Free();
    }

    private async Task CheckKittiwake()
    {
        var coast = GD.Load<VoyageCoastDefinition>(Kittiwake);
        var slot = new VoyageSceneSlot(coast.CollisionAndTerrain, coast.Center, VoyageSceneSlot.Layer.Near);
        slot.Reuse(GD.Load<PackedScene>(coast.CollisionAndTerrain));
        slot.Stage(Vector2.Zero);
        while (slot.CanInstall) slot.InstallStep(_stage);
        slot.ApplyVisibility();
        var charts = ReadCharts(_stage.GetNode<Node3D>("KittiwakeCoast"));
        var offset = new Vector3(coast.Center.X, 0, coast.Center.Y);
        float open = await Compare(charts, new("kittiwake-open", offset + new Vector3(0, 26, -7), offset + new Vector3(0.1f, 24, -7.1f)));
        RequireOpen(open, "Kittiwake");
        var shore = new Shot("kittiwake-shore", offset + new Vector3(35, 11, -131), offset + new Vector3(30, 10, -92));
        await Compare(charts, shore);
        var underJetty = new Shot("kittiwake-jetty", offset + new Vector3(5.0f, 1.1f, -123.7f),
            offset + new Vector3(2.65f, 0.735f, -123.575f));
        float sheltered = await Compare(charts, underJetty);
        if (sheltered > 0.80f) throw new InvalidOperationException("The jetty must shade the bank below it.");
        await CheckRebase(slot, underJetty);
        slot.Deactivate();
    }

    private async Task CheckRebase(VoyageSceneSlot slot, Shot shore)
    {
        var frame = new VoyageFrame();
        using var before = await Capture(shore.Name + "-before-origin");
        var shift = frame.RebaseNear(_camera.GlobalPosition);
        if (shift.IsZeroApprox()) throw new InvalidOperationException("The shore view must cross the origin migration threshold.");
        slot.Rebase(frame.Origin);
        _camera.GlobalPosition += shift;
        _camera.ResetPhysicsInterpolation();
        using var after = await Capture(shore.Name + "-after-origin", 1);
        float change = MeanChange(before, after);
        GD.Print($"Kittiwake origin moved to {frame.Origin}, first-frame average RGB change {change * 255f:F3}/255.");
        if (change > DisplayCode) throw new InvalidOperationException("Skylight changed across the voyage origin cut.");
    }

    private static Chart[] ReadCharts(Node3D terrain)
    {
        var data = terrain.GetNode<TerrainSkylight>("TerrainSkylight").Data;
        return data.Charts.Keys.SelectMany(path =>
            WindowRockSections.RenderMeshes(terrain.GetNode<MeshInstance3D>(path))).Select(mesh =>
        {
            var region = mesh.GetInstanceShaderParameter(TerrainSkylight.ChartParameter).AsVector4();
            if (region.Z <= 0f) throw new InvalidOperationException($"Skylight is not bound on {mesh.GetPath()}.");
            return new Chart(mesh, region);
        }).ToArray();
    }

    private async Task<float> Compare(Chart[] charts, Shot shot)
    {
        _camera.LookAtFromPosition(shot.Eye, shot.Target);
        _camera.ResetPhysicsInterpolation();
        using var on = await Capture(shot.Name + "-on");
        foreach (var chart in charts) chart.Mesh.SetInstanceShaderParameter(TerrainSkylight.ChartParameter, Vector4.Zero);
        using var off = await Capture(shot.Name + "-off");
        foreach (var chart in charts) chart.Mesh.SetInstanceShaderParameter(TerrainSkylight.ChartParameter, chart.Region);
        float before = CenterLuminance(off);
        float after = CenterLuminance(on);
        if (before < 0.08f) throw new InvalidOperationException($"{shot.Name} needs a readable terrain sample.");
        GD.Print($"{shot.Name}: {before * 255f:F1} -> {after * 255f:F1} brightness, ratio {after / before:F3}.");
        return after / before;
    }

    private async Task<Image> Capture(string label, int frames = 6)
    {
        for (int i = 0; i < frames; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = SdrReferenceCapture.Read(Root);
        if (_capture && image.SavePng($"{Captures}/{label}.png") != Error.Ok)
            throw new InvalidOperationException($"Cannot save the {label} frame.");
        return image;
    }

    private static void RequireOpen(float ratio, string label)
    {
        if (Mathf.Abs(ratio - 1f) > 0.01f)
            throw new InvalidOperationException($"{label} open terrain changed brightness by {(ratio - 1f):P1}.");
    }

    private static float CenterLuminance(Image image)
    {
        const int patch = 10;
        var center = image.GetSize() / 2;
        float sum = 0f;
        for (int y = -patch; y <= patch; y++)
        for (int x = -patch; x <= patch; x++)
            sum += image.GetPixel(center.X + x, center.Y + y).Luminance;
        return sum / Mathf.Pow(2 * patch + 1, 2);
    }

    private static float MeanChange(Image before, Image after)
    {
        var size = before.GetSize();
        if (size != after.GetSize()) throw new InvalidOperationException("Origin views differ in size.");
        float difference = 0f;
        int samples = 0;
        for (int y = 0; y < size.Y; y += 3)
        for (int x = 0; x < size.X; x += 3)
        {
            var a = before.GetPixel(x, y);
            var b = after.GetPixel(x, y);
            difference += (Mathf.Abs(a.R - b.R) + Mathf.Abs(a.G - b.G) + Mathf.Abs(a.B - b.B)) / 3f;
            samples++;
        }
        return difference / samples;
    }
}
