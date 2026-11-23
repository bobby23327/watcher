using Godot;
using System;
using System.Threading.Tasks;

public partial class BeaconVolume : AsyncSceneTest
{
    private const string OutputDirectory = "user://beacon-volume";
    private static readonly Vector2I CaptureSize = new(800, 450);
    private static readonly Vector3 ShaftCentre = new(0.0f, 14.27f, -15.0f);
    private const int SettlingFrames = 8;
    private const float MinimumDisplaySignal = 0.015f;
    private LighthouseBeacon _beacon;
    private MarineFog _fog;
    private Camera3D _camera;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetCurrentRenderingMethod() != "forward_plus" || DisplayServer.GetName() == "headless")
            throw new InvalidOperationException("Volumetric scattering requires the Forward+ graphics renderer.");
        Root.HdrOutputRequested = false;
        Root.Size = CaptureSize;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        PrepareWorld();
        await Frames(60);
        using var lit = await Capture("illuminated");
        _fog._Process(8.0);
        using var moved = await Capture("advected");
        var blocker = AddOccluder();
        using var shadow = await Capture("shadowed");
        blocker.Hide();
        _beacon.Powered = false;
        using var unlit = await Capture("unpowered");
        CheckVolume(lit, moved, shadow, unlit);
        await CheckProjectedBeam(blocker, moved);
        Quit();
    }

    private async Task CheckProjectedBeam(MeshInstance3D blocker, Image nativeFog)
    {
        _beacon.Powered = true;
        using var amber = await Capture("projected-amber");
        blocker.Show();
        using var shadow = await Capture("projected-shadow");
        blocker.Hide();
        _beacon.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Ultraviolet;
        using var violet = await Capture("projected-violet");
        var axis = SampleAxis(amber);
        var blocked = SampleAxis(shadow);
        var filtered = SampleAxis(violet);
        GD.Print($"Projected beam: amber {axis}, blocked {blocked}, violet {filtered}.");
        const float minimumCoreContrast = 0.10f;
        if (axis.Luminance < SampleAxis(nativeFog).Luminance + minimumCoreContrast)
            throw new InvalidOperationException("The resolved beam core made no measurable contribution.");
        if (axis.R <= axis.B || filtered.B <= filtered.R || blocked.Luminance > 0.22f * axis.Luminance)
            throw new InvalidOperationException("The resolved beam lost its filter response or projected shadow.");
    }

    private Color SampleAxis(Image image)
    {
        const int nearestMetres = 10;
        const int farthestMetres = 21;
        var sum = Colors.Transparent;
        for (int depth = nearestMetres; depth <= farthestMetres; depth++)
        {
            var pixel = (Vector2I)_camera.UnprojectPosition(ShaftCentre with { Z = -depth });
            sum += image.GetPixelv(pixel);
        }
        return sum / (farthestMetres - nearestMetres + 1);
    }

    private void PrepareWorld()
    {
        var world = new Node3D();
        Root.AddChild(world);
        world.AddChild(new WorldEnvironment { Environment = MakeAtmosphere() });
        var tower = GD.Load<PackedScene>("res://world/lighthouse/lighthouse.tscn").Instantiate<Node3D>();
        world.AddChild(tower);
        _fog = tower.GetNode<MarineFog>("MarineFog");
        _beacon = tower.GetNode<LighthouseBeacon>("Beacon");
        _beacon.RotationsPerMinute = 0.0f;
        _beacon.Rotation = Vector3.Zero;
        tower.GetNode<MeshInstance3D>("Beacon/Beam").Hide();
        _fog.SetWeatherBlend(Vector2.Right);
        _fog.SetProcess(false);
        _camera = new Camera3D { Fov = 32.0f, Position = new Vector3(14, 15.6f, -20) };
        world.AddChild(_camera);
        _camera.LookAt(ShaftCentre);
        _camera.MakeCurrent();
    }

    private static Godot.Environment MakeAtmosphere() => new()
    {
        BackgroundMode = Godot.Environment.BGMode.Color,
        BackgroundColor = Colors.Black,
        AmbientLightSource = Godot.Environment.AmbientSource.Disabled,
        VolumetricFogEnabled = true,
        VolumetricFogDensity = 0.0f,
        VolumetricFogLength = 112.0f,
        VolumetricFogDetailSpread = 2.3f,
        VolumetricFogAnisotropy = 0.32f,
        VolumetricFogAmbientInject = 0.22f,
        VolumetricFogGIInject = 0.0f,
        VolumetricFogTemporalReprojectionEnabled = false,
        VolumetricFogSkyAffect = 1.0f
    };

    private MeshInstance3D AddOccluder()
    {
        var blocker = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(3.4f, 4.2f, 0.22f) },
            Position = new Vector3(0, 14.27f, -6.9f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.ShadowsOnly
        };
        Root.AddChild(blocker);
        return blocker;
    }

    private async Task<Image> Capture(string label)
    {
        await Frames(SettlingFrames);
        var image = SdrReferenceCapture.Read(Root);
        string output = ProjectSettings.GlobalizePath(OutputDirectory);
        if (DirAccess.MakeDirRecursiveAbsolute(output) != Error.Ok
            || image.SavePng(output.PathJoin(label + ".png")) != Error.Ok)
            throw new InvalidOperationException("Could not save fog comparison in " + output);
        return image;
    }

    private async Task Frames(int count)
    {
        for (int frame = 0; frame < count; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private void CheckVolume(Image illuminated, Image advected, Image shadowed, Image unpowered)
    {
        float light = 0, drift = 0, blocked = 0, off = 0;
        int samples = 0;
        for (int depth = 10; depth <= 21; depth++)
        {
            for (int height = -2; height <= 2; height++)
            {
                var pixel = (Vector2I)_camera.UnprojectPosition(new Vector3(0, ShaftCentre.Y + height * 0.23f, -depth));
                float before = illuminated.GetPixelv(pixel).Luminance;
                float after = advected.GetPixelv(pixel).Luminance;
                light += after;
                drift += Mathf.Abs(after - before);
                blocked += shadowed.GetPixelv(pixel).Luminance;
                off += unpowered.GetPixelv(pixel).Luminance;
                samples++;
            }
        }
        GD.Print($"Volume samples {samples}: lit {light/samples:F4}, advection delta {drift/samples:F4}, shadow {blocked/samples:F4}, off {off/samples:F4}");
        if (light / samples < MinimumDisplaySignal || drift / samples < 0.002f || blocked > 0.4f * light || off > 0.07f * light)
            throw new InvalidOperationException("The screen-space samples did not resolve moving, shadowed volume light.");
    }
}
