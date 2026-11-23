using Godot;
using System;
using System.Threading.Tasks;

// The receiver layer excludes direct lamps, so a turning or extinguished light can only change its pixels through GI.
public partial class BeaconBounce : AsyncSceneTest
{
    private const uint ReceivingSurface = 2, EmitterSurfaces = 1, HiddenGeometry = 4;
    private const int SettleFrames = 10;
    private const float MinimumRedChange = 0.00005f, UnlitThreshold = 0.00002f;
    private const int MinimumAffectedPixels = 100;
    private const float TowerFoundation = 22.0f;
    private static readonly Vector2I CaptureSize = new(320, 180);
    private readonly SubViewport _view = new();
    private readonly Camera3D _eye = new();
    private LighthouseBeacon _beacon;
    private Node3D _volumes;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The beacon bounce test requires Forward+.");
        PrepareView();
        PrepareSurfaces();
        _volumes = GD.Load<PackedScene>("res://world/lighting/bounce/beacon_bounce.tscn").Instantiate<Node3D>();
        _view.AddChild(_volumes);
        await CheckCliff();
        await CheckCeiling();
        Quit();
    }

    private void PrepareView()
    {
        _view.Size = CaptureSize;
        _view.OwnWorld3D = true;
        _view.UseHdr2D = true;
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        Root.AddChild(_view);
        var dark = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black };
        dark.AmbientLightSource = Godot.Environment.AmbientSource.Disabled;
        dark.ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled;
        _eye.Environment = dark;
        _eye.CullMask = ReceivingSurface | EmitterSurfaces;
        _view.AddChild(_eye);
        _eye.MakeCurrent();
    }

    private void PrepareSurfaces()
    {
        var tower = GD.Load<PackedScene>("res://world/lighthouse/lighthouse.tscn").Instantiate<Node3D>();
        tower.Position = Vector3.Up * TowerFoundation;
        _view.AddChild(tower);
        _beacon = tower.GetNode<LighthouseBeacon>("Beacon");
        _beacon.RotationsPerMinute = 0.0f;
        foreach (MeshInstance3D mesh in tower.FindChildren("*", "MeshInstance3D", true, false))
            mesh.Layers = HiddenGeometry;
        foreach (Light3D lamp in tower.FindChildren("*", "Light3D", true, false))
        {
            lamp.LightCullMask = EmitterSurfaces;
            if (!_beacon.IsAncestorOf(lamp))
                lamp.Visible = false;
        }
        foreach (MeshInstance3D mesh in tower.GetNode<Node3D>("LanternRoom/CopperRoof").FindChildren("*", "MeshInstance3D", true, false))
            mesh.Layers = ReceivingSurface;
        var rock = new MeshInstance3D { Layers = ReceivingSurface, Mesh = GD.Load<ArrayMesh>("res://world/island/meshes/basalt_columns.res") };
        rock.MaterialOverride = GD.Load<ShaderMaterial>("res://world/island/materials/basalt.tres");
        _view.AddChild(rock);
    }

    private async Task CheckCliff()
    {
        _eye.LookAtFromPosition(new Vector3(25, 26, 8), new Vector3(22, 17, 0));
        _beacon.Rotation = Vector3.Up * -Mathf.Pi / 2;
        using var lit = await Capture();
        _beacon.Rotation += Vector3.Up * Mathf.Pi;
        using var turned = await Capture();
        _beacon.Rotation -= Vector3.Up * Mathf.Pi;
        _volumes.Hide();
        using var disabled = await Capture();
        _volumes.Show();
        CheckDelta("Cliff, sweep turned", lit, turned);
        CheckDelta("Cliff, probes disabled", lit, disabled);
        await CheckCliffShadow();
    }

    private async Task CheckCliffShadow()
    {
        var spill = _beacon.GetNode<SpotLight3D>("Projector/LowerSpill");
        spill.LightCullMask |= ReceivingSurface;
        _volumes.Hide();
        using var directOnly = await Capture();
        _volumes.Show();
        using var combined = await Capture();
        CheckDelta("Cliff outside direct light", combined, directOnly, true);
        spill.LightCullMask = EmitterSurfaces;
    }

    private async Task CheckCeiling()
    {
        _eye.LookAtFromPosition(new Vector3(0.5f, 36.2f, 0.4f), new Vector3(2.8f, 38.45f, 0.25f));
        using var lit = await Capture();
        _beacon.Rotation += Vector3.Up * Mathf.Pi;
        using var turned = await Capture();
        _beacon.Rotation -= Vector3.Up * Mathf.Pi;
        _beacon.Powered = false;
        using var dark = await Capture();
        CheckDelta("Lantern ceiling, power off", lit, dark);
        CheckDelta("Lantern ceiling, sweep turned", lit, turned);
    }

    private async Task<Image> Capture()
    {
        for (int frame = 0; frame < SettleFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return _view.GetTexture().GetImage();
    }

    private static void CheckDelta(string view, Image lit, Image dark, bool sampleShadows = false)
    {
        var delta = Colors.Black;
        int pixels = 0;
        for (int y = 0; y < lit.GetHeight(); y++)
            for (int x = 0; x < lit.GetWidth(); x++)
            {
                var reference = dark.GetPixel(x, y);
                if (sampleShadows && reference.R > UnlitThreshold)
                    continue;
                var diff = lit.GetPixel(x, y) - reference;
                delta += diff;
                if (diff.R > MinimumRedChange)
                    pixels++;
            }
        delta /= lit.GetWidth() * lit.GetHeight();
        GD.Print($"{view}: {lit.GetFormat()}, mean linear RGB delta {delta.R:F7}, {delta.G:F7}, {delta.B:F7}; {pixels} responsive pixels.");
        if (pixels < MinimumAffectedPixels || delta.R <= delta.B)
            throw new InvalidOperationException($"{view} has no measurable warm dynamic bounce.");
    }
}
