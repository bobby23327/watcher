using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class WaterContactCaptureTest : AsyncSceneTest
{
    private const string ProbeCode = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/water_contact_volume.gdshaderinc"
        uniform vec3 probes[16];
        void fragment() {
            vec3 p = probes[int(FRAGCOORD.x)];
            COLOR = vec4(volume_contact_foam(p.xz, p.y), float(volume_contact_footprint(p.xz)), 0., 1.);
        }
        """;
    private readonly Node3D _coast = new();
    private readonly WaterContactCapture _capture = new();
    private readonly SubViewport _probe = new();
    private readonly ShaderMaterial _ink = new();
    private readonly Vector3[] _points = [
        new(0,0,0), new(0,1.5f,0), new(4,0,0), new(4,2,0), new(4,-2,0),
        new(8,0,0), new(12,0,0), new(8,1.20f,0.45f), new(8,0.30f,-0.45f), new(8,0.30f,0.45f), new(30,0,0),
        new(0,-0.98f,0), new(0,0.58f,0), new(6,0,13.77f), new(6,-0.8f,13.77f), new(6,0.90f,13.77f)];
    private MeshInstance3D _upper, _lower;
    private Buoy _buoy;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new InvalidOperationException("Contact depth needs Forward+.");
        SetUp();
        using var first = await Render(true);
        Check(_capture.GetNode<SubViewport>("UpperContact").Disable3D && _capture.GetNode<SubViewport>("LowerContact").Disable3D,
            "Water contact heights must draw without waking a 3D rendering pass.");
        CheckIntervals(first);
        if (OS.GetCmdlineUserArgs().Contains("capture")) WriteEvidence(first, "original");
        if (OS.GetCmdlineUserArgs().Contains("timing")) await MeasureGearcase();
        await CheckRebase();
        await CheckMoveAndRelease();
        GD.Print("Per-solid orthographic contact passed the buoy, launch gearcase, tilted hull, separated solids, moving volume, empty capture, and chart rebase.");
        Quit();
    }

    private async Task CheckRebase()
    {
        _coast.Position = new Vector3(-1024, 3f, 2048);
        _coast.Rotation = Vector3.Up * 0.44f;
        _coast.ResetPhysicsInterpolation();
        using var rebased = await Render(true);
        if (OS.GetCmdlineUserArgs().Contains("capture")) WriteEvidence(rebased, "rebased");
        CheckIntervals(rebased);
        await ToSignal(this, SignalName.PhysicsFrame);
        using var settled = await Render(true);
        CheckIntervals(settled);
    }

    private async Task CheckMoveAndRelease()
    {
        _upper.Hide();
        _lower.Position = new Vector3(4, 0, 0);
        _lower.ResetPhysicsInterpolation();
        using var moved = await Render(true);
        Check(moved.GetPixel(2,0).R > 0.90f && moved.GetPixel(3,0).R == 0f,
            $"Moving a volume reused an old face: new {moved.GetPixel(2,0).R:F3}, old {moved.GetPixel(3,0).R:F3}.");
        using var empty = await Render(false);
        for (int i = 0; i < _points.Length; i++) Check(empty.GetPixel(i, 0).R == 0, "Offscreen volume left a contact source.");
        _ = _capture.Prepare(_coast, Vector2.Zero, 32f);
        _capture.Bind(_ink, _probe);
        var atlas = _capture.GetNode<SubViewport>("UpperContact");
        _coast.Free();
        Check(!GodotObject.IsInstanceValid(atlas) && _ink.GetShaderParameter("contact_atlas_layout").AsVector2I() == Vector2I.Zero,
            "Releasing the contact owner retained a live viewport or published volume.");
        _probe.Free();
    }

    private void SetUp()
    {
        Root.AddChild(_coast);
        _coast.AddChild(_capture);
        Check(!_capture.Prepare(_coast, Vector2.Zero, 32f) && _capture.GetChildCount() == 0, "An empty contact set allocated capture cameras.");
        _buoy = GD.Load<PackedScene>("res://world/harbour/warning_buoy.tscn").Instantiate<Buoy>();
        _coast.AddChild(_buoy);
        PlaceLaunchGearcase();
        _upper = Box(new Vector3(4, 2, 0), Vector3.One, true);
        _lower = Box(new Vector3(4, -2, 0), Vector3.One, true);
        var tilted = Box(new Vector3(8, 0.75f, 0), new Vector3(1f, 0.4f, 2f), true);
        tilted.Rotation = Vector3.Right * -Mathf.Pi / 4;
        Box(new Vector3(12,0,0), Vector3.One, false);
        _ink.Shader = new Shader { Code = ProbeCode };
        _ink.SetShaderParameter("probes", _points);
        _probe.Size = new Vector2I(_points.Length, 2);
        _probe.Disable3D = true;
        _probe.UseHdr2D = true;
        _probe.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        _probe.AddChild(new ColorRect { Size = _probe.Size, Material = _ink });
        Root.AddChild(_probe);
    }

    private void PlaceLaunchGearcase()
    {
        var launch = GD.Load<PackedScene>("res://game/voyage/boat/survey_boat.tscn").Instantiate<SurveyBoat>();
        var leg = launch.GetNode<CollisionShape3D>("OutboardLeg");
        var marker = launch.GetNode<WaterContactVolume>("OutboardContact");
        Check(marker.Geometry == leg, "The launch contact marker must follow its submerged outboard leg.");
        marker.Owner = null;
        leg.Owner = null;
        launch.RemoveChild(marker);
        launch.RemoveChild(leg);
        var body = new StaticBody3D { Position = new Vector3(6, 0, 10) };
        body.AddChild(leg);
        body.AddChild(marker);
        _coast.AddChild(body);
        launch.Free();
    }

    private MeshInstance3D Box(Vector3 location, Vector3 size, bool mark)
    {
        var mesh = new MeshInstance3D { Position = location, Mesh = new BoxMesh { Size = size } };
        _coast.AddChild(mesh);
        if (mark) mesh.AddChild(new WaterContactVolume { Geometry = mesh });
        return mesh;
    }

    private async Task<Image> Render(bool nearby)
    {
        var eye = nearby ? Vector2.Zero : new Vector2(1000, 1000);
        Check(_capture.Prepare(_coast, eye, 32f) == nearby, "Incorrect set of active water contact volumes.");
        _capture.Bind(_ink, _probe);
        _probe.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = _probe.GetTexture().GetImage();
        Check(image.GetWidth() == _points.Length, "The contact probe did not render its samples.");
        return image;
    }

    private static void CheckIntervals(Image field)
    {
        GD.Print("Contact probes R: " + string.Join(" ", Enumerable.Range(0, field.GetWidth()).Select(i => field.GetPixel(i, 0).R.ToString("F3"))));
        int[] inside = [0,3,4,7,8,13];
        int[] outside = [1,2,5,6,9,10,14,15];
        foreach (int i in inside) Check(field.GetPixel(i,0).R > 0.8f, $"Expected immersed sample {i}, got {field.GetPixel(i,0).R}.");
        foreach (int i in outside) Check(field.GetPixel(i,0).R < 0.01f, $"Unoccupied sample {i} has {field.GetPixel(i,0).R} contact.");
        foreach (int i in new[] { 11, 12 }) Check(field.GetPixel(i,0).R is > 0.30f and < 0.60f,
            $"A point 7 cm inside the physical buoy boundary must enter its 15 cm contact ramp, got {field.GetPixel(i,0).R}.");
        GD.Print($"Contact coverage: buoy {field.GetPixel(0,0).R:F3}, stack gap {field.GetPixel(2,0).R:F3}, " +
            $"buoy lower/upper 7 cm {field.GetPixel(11,0).R:F3}/{field.GetPixel(12,0).R:F3}, gearcase {field.GetPixel(13,0).R:F3}.");
    }

    private void WriteEvidence(Image samples, string stage)
    {
        string dir = ProjectSettings.GlobalizePath("res://.godot/contact-evidence/" + stage);
        Directory.CreateDirectory(dir);
        foreach (var view in _capture.GetChildren().OfType<SubViewport>())
        {
            using var field = view.GetTexture().GetImage();
            if (field.SaveExr(Path.Combine(dir, view.Name + ".exr")) != Error.Ok)
                throw new IOException("Could not save the encoded orthographic contact height.");
        }
        using var domains = _ink.GetShaderParameter("contact_body_domains").As<Texture2D>().GetImage();
        if (domains.SaveExr(Path.Combine(dir, "Domains.exr")) != Error.Ok) throw new IOException("Could not save contact domains.");
        if (samples.SaveExr(Path.Combine(dir, "Coverage.exr")) != Error.Ok) throw new IOException("Could not save contact coverage.");
    }

    private async Task MeasureGearcase()
    {
        if (System.Environment.GetCommandLineArgs().TakeWhile(a => a != "--").Contains("--fixed-fps"))
            throw new InvalidOperationException("Use the real clock for contact capture timings.");
        var probes = _capture.GetChildren().OfType<SubViewport>().Select(v =>
        {
            var rid = v.GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(rid, true);
            return new ViewportGpuTimestamps(RenderingServer.GetRenderingDevice(), rid);
        }).ToArray();
        for (int i = 0; i < 96; i++)
        {
            Check(_capture.Prepare(_coast, new Vector2(6f, 13.77f), 2f), "Lost the isolated real gearcase.");
            _capture.Bind(_ink, _probe);
            _probe.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (i >= 24) foreach (var probe in probes) probe.Poll();
        }
        RenderingServer.ForceSync();
        var stamps = probes.SelectMany(p => p.Read(72)).ToArray();
        double units = ViewportGpuTimestamps.UnitsPerMillisecond(probes[0].Read(72));
        var sums = stamps.GroupBy(s => s.frame).Where(g => g.Count() == 2)
            .Select(g => g.Sum(s => (s.end - s.begin) / units)).Order().ToArray();
        Check(sums.Length >= 68, "Missing paired upper/lower contact GPU timestamps.");
        GD.Print($"Real gearcase: two 64x64 captures, {sums.Length} paired GPU frames, P50/P95 {sums[(sums.Length-1)/2]:F5}/{sums[(int)Math.Ceiling(sums.Length*0.95)-1]:F5} ms.");
    }

    private static void Check(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException(message);
    }
}
