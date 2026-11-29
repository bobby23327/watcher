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
    private const float OffshoreFov = 55;
    private const float MinimumSdrRedGain = 0.045f;
    private const float MinimumSdrVioletBlueGain = 0.02f;
    private const float Percentile = 0.75f;
    private static readonly Vector2 SweepHeading = new Vector2(0.34f, 0.94f).Normalized();
    private Main _game;
    private Camera3D _eye;
    private LighthouseBeacon _beacon;
    private Vector3 _eyePosition;
    private Vector2 _sweepOrigin;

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
        _game.SuspendOnFocusLoss = false;
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = CaptureDirectory.PathJoin("settings.cfg");
        Root.AddChild(_game);
        _game.Voyage.SetPlayerActive(false);
        var station = _game.Station;
        if (station.SetWeather(WatchStation.SeaState.BlueHour) != Error.Ok ||
            station.Clock.SetHour(Midnight) != Error.Ok || station.Clock.SetRateMultiplier(0) != Error.Ok)
            throw new InvalidOperationException("Cannot freeze midnight swells for the sweep reference.");
        _beacon = station.RequireFixture<LighthouseBeacon>(station.Coast.BeaconFixture);
        _beacon.RotationsPerMinute = 0.0f;
        _beacon.OffshoreQuality = LighthouseBeacon.BeamQuality.High;
        _beacon.GlobalRotation = Vector3.Up * Mathf.Atan2(-SweepHeading.X, -SweepHeading.Y);
        FrameSweep();
    }

    private void FrameSweep()
    {
        const float FootprintInsetMeters = 20f;
        const float EyeDistanceMeters = 105f;
        const float EyeHeightMeters = 42f;
        const float TowerFramingWeight = 0.27f;
        var spill = _beacon.GetNode<SpotLight3D>("%LowerSpill");
        var axis = -spill.GlobalBasis.Z.Normalized();
        if (axis.Y >= 0.0f) throw new InvalidOperationException("The lighthouse spill must point down at the sea.");
        var heading = new Vector3(SweepHeading.X, 0.0f, SweepHeading.Y);
        var footprint = spill.GlobalPosition - axis * (spill.GlobalPosition.Y / axis.Y) - heading * FootprintInsetMeters;
        _sweepOrigin = new Vector2(footprint.X, footprint.Z);
        _eyePosition = footprint + heading * EyeDistanceMeters + Vector3.Up * EyeHeightMeters;
        _eye = (Camera3D)_game.Player.Lens.Duplicate();
        _eye.Fov = OffshoreFov;
        _game.AddChild(_eye);
        _eye.LookAtFromPosition(_eyePosition, footprint.Lerp(_beacon.GlobalPosition, TowerFramingWeight), Vector3.Up);
        _eye.ResetPhysicsInterpolation();
        _eye.MakeCurrent();
    }

    private async Task<Image> Capture(string frameName)
    {
        for (int frame = 0; frame < SettleFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (_eye != Root.GetCamera3D() || !_eye.GlobalPosition.IsEqualApprox(_eyePosition))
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
        _beacon.OffshoreQuality = LighthouseBeacon.BeamQuality.Off;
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
        const int halfLengthMeters = 24, halfWidthMeters = 4;
        var across = SweepHeading.Orthogonal();
        var pixels = new List<Vector2I>();
        for (int distance = -halfLengthMeters; distance <= halfLengthMeters; distance++)
        for (int lateral = -halfWidthMeters; lateral <= halfWidthMeters; lateral++)
        {
            var xz = _sweepOrigin + distance * SweepHeading + lateral * across;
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
