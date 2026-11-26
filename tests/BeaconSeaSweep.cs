using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class BeaconSeaSweep : AsyncSceneTest
{
    private const string CaptureDirectory = "res://.godot/beacon-sea";
    private const int SettleFrames = 32;
    private const float Midnight = 0;
    private const float TurnPastWaterDegrees = 75;
    private const float OffshoreFov = 48;
    private const float MinimumSdrRedGain = 0.045f;
    private const float MinimumSdrVioletBlueGain = 0.02f;
    private const float Percentile = 0.75f;
    private static readonly Vector2 SweepHeading = new Vector2(0.34f, 0.94f).Normalized();
    private static readonly Vector3 OffshoreEye = new(44, 31, 111);
    private static readonly Vector3 CoastFraming = new(9, 13, 28);
    private Main _game;
    private Camera3D _eye;
    private LighthouseBeacon _beacon;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The sea sweep reference requires a graphics device.");
        if (DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(CaptureDirectory)) != Error.Ok)
            throw new InvalidOperationException("Cannot create the sea sweep capture directory.");
        StageCoast();
        try
        {
            await InspectSweep();
        }
        finally
        {
            await ReleaseCoast();
        }
        Quit();
    }

    private async Task InspectSweep()
    {
        using var facing = await Capture("Facing");
        var facingRotation = _beacon.Rotation;
        _beacon.RotateY(Mathf.DegToRad(TurnPastWaterDegrees));
        using var past = await Capture("Past");
        _beacon.Rotation = facingRotation;
        _beacon.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Ultraviolet;
        using var violet = await Capture("Violet");
        _beacon.CurrentOpticalFilter = LighthouseBeacon.OpticalFilter.Amber;
        _beacon.Powered = false;
        using var off = await Capture("Off");
        CheckFootprint(facing, past, off, violet);
        await CheckSurfaceOnly();
    }

    private async Task ReleaseCoast()
    {
        Root.FocusEntered -= RestoreCamera;
        Root.FocusExited -= RestoreCamera;
        foreach (AudioStreamPlayer3D voice in _game.FindChildren("*", "AudioStreamPlayer3D", true, false)) voice.Stop();
        foreach (AudioStreamPlayer voice in _game.FindChildren("*", "AudioStreamPlayer", true, false)) voice.Stop();
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        ulong deadline = Time.GetTicksMsec() + OceanParticlesBenchmark.AudioDrainMs;
        // Let the renderer retire the released camera's in-flight buffers before quitting the graphics driver.
        for (int frame = 0; frame < 8 || Time.GetTicksMsec() < deadline; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private void StageCoast()
    {
        Root.HdrOutputRequested = false;
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = CaptureDirectory.PathJoin("settings.cfg");
        Root.AddChild(_game);
        _game.Player.SetControlled(false);
        _game.Player.DisableMode = CollisionObject3D.DisableModeEnum.KeepActive;
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        var station = _game.Station;
        if (station.SetWeather(WatchStation.SeaState.BlueHour) != Error.Ok ||
            station.Clock.SetHour(Midnight) != Error.Ok || station.Clock.SetRateMultiplier(0) != Error.Ok)
            throw new InvalidOperationException("Cannot freeze midnight swells for the sweep reference.");
        _eye = _game.Player.Lens;
        _eye.Fov = OffshoreFov;
        RestoreCamera();
        Root.FocusEntered += RestoreCamera;
        Root.FocusExited += RestoreCamera;
        _beacon = station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        _beacon.Rotation = Vector3.Up * Mathf.Atan2(-SweepHeading.X, -SweepHeading.Y);
    }

    private void RestoreCamera()
    {
        _game.Player.SetControlled(false);
        _eye.LookAtFromPosition(OffshoreEye, CoastFraming, Vector3.Up);
    }

    private async Task<Image> Capture(string frameName)
    {
        for (int frame = 0; frame < SettleFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (_eye != Root.GetCamera3D() || !_eye.GlobalPosition.IsEqualApprox(OffshoreEye))
            throw new InvalidOperationException("The offshore camera moved during capture.");
        var image = SdrReferenceCapture.Read(Root);
        var result = image.SavePng(CaptureDirectory.PathJoin(frameName + ".png"));
        if (result != Error.Ok)
            throw new InvalidOperationException($"Cannot save {frameName}: {result}.");
        return image;
    }

    private async Task CheckSurfaceOnly()
    {
        // Air scattering and lens bloom can brighten the view even if the waves receive no light.
        var air = _game.Station.GetNode<WorldEnvironment>("Weather/MaritimeAir").Environment;
        air.GlowEnabled = false;
        air.VolumetricFogEnabled = false;
        using var off = await Capture("SurfaceOff");
        _beacon.Powered = true;
        _beacon.GetNode<MeshInstance3D>("%Beam").Hide();
        _beacon.GetNode<MeshInstance3D>("%LensAperture").Hide();
        using var facing = await Capture("SurfaceFacing");
        CheckContrast(SurfacePixels(facing.GetSize()), p => facing.GetPixelv(p).R - off.GetPixelv(p).R,
            MinimumSdrRedGain, "direct surface lighting, SDR red");
    }

    private void CheckFootprint(Image facing, Image past, Image off, Image violet)
    {
        var pixels = SurfacePixels(facing.GetSize());
        CheckContrast(pixels, p => facing.GetPixelv(p).R - Mathf.Max(past.GetPixelv(p).R, off.GetPixelv(p).R),
            MinimumSdrRedGain, "amber vs. rotated and off, SDR red");
        CheckContrast(pixels, p => violet.GetPixelv(p).B - Mathf.Max(facing.GetPixelv(p).B, off.GetPixelv(p).B),
            MinimumSdrVioletBlueGain, "violet vs. amber and off, SDR blue");
    }

    private List<Vector2I> SurfacePixels(Vector2I imageSize)
    {
        const int nearMeters = 46, farMeters = 94, halfWidthMeters = 4;
        var across = SweepHeading.Orthogonal();
        var pixels = new List<Vector2I>();
        for (int distance = nearMeters; distance <= farMeters; distance++)
        for (int lateral = -halfWidthMeters; lateral <= halfWidthMeters; lateral++)
        {
            var xz = distance * SweepHeading + lateral * across;
            pixels.Add(ProjectWater(xz, imageSize));
        }
        return pixels;
    }

    private static void CheckContrast(List<Vector2I> pixels, Converter<Vector2I, float> sample, float minimum, string label)
    {
        var contrast = pixels.ConvertAll(sample);
        contrast.Sort();
        float gain = contrast[Mathf.FloorToInt((contrast.Count - 1) * Percentile)];
        GD.Print($"Midnight sea sweep, {label}: {contrast.Count} surface samples; P75 gain {gain:F3}.");
        if (gain < minimum)
            throw new InvalidOperationException($"The sea sweep lacks {label}: {gain:F3} < {minimum:F3}.");
    }

    private Vector2I ProjectWater(Vector2 xz, Vector2I imageSize)
    {
        var point = new Vector3(xz.X, _game.Station.SeaHeightAt(xz), xz.Y);
        if (!_eye.IsPositionInFrustum(point))
            throw new InvalidOperationException($"Water sample {point} left the capture.");
        var uv = _eye.UnprojectPosition(point) / _eye.GetViewport().GetVisibleRect().Size;
        return (Vector2I)(uv * imageSize);
    }
}
