using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Watcher.Domain.Environment;

public partial class WatchOffshoreResumeTest : WatchStartupTest
{
    private const float OpenSeaNorthing = -1450f;
    private const float LanternLookPitch = 0.08f;
    private const double SavedPlaybackSeconds = 95d;
    private const float HandoffPositionTolerance = 0.02f;
    private const float SignalContrast = 0.035f;
    private const float NearshoreTestRange = 220f;
    private const int RenderSettlingFrames = 12;
    private static readonly TimeSpan PlacementTimeout = TimeSpan.FromMinutes(2);
    private string ConfigPath => SavePath + ".cfg";
    private bool HasGraphics => RenderingServer.GetRenderingDevice() != null;

    protected override async Task RunTest()
    {
        WriteVoyage();
        WriteSettings();
        NodeAdded += IsolateSettings;
        try
        {
            await OpenFromStartup();
            await WaitForHelm();
            RequireSummitDeferred();
            var opening = CheckOpeningSignal();
            if (HasGraphics) await CheckRenderedSignal(opening);
            else await CheckHandoff(opening);
        }
        finally
        {
            NodeAdded -= IsolateSettings;
            await ClosePatrol();
            File.Delete(ProjectSettings.GlobalizePath(ConfigPath));
        }
        Quit();
    }

    private void WriteVoyage()
    {
        var chart = VoyageChart.Load();
        var position = new VoyageSavePosition(0, 0, OpenSeaNorthing);
        var player = new VoyagePlayerState(position, Mathf.Pi, LanternLookPitch, default, Driving: true);
        var boat = new VoyageBoatState(position, Mathf.Pi, default, VoyageSaveMooring.Free, 0, 0, 0, null);
        var environment = new VoyageEnvironmentState(0, (int)WeatherPreset.SeaBreeze, SavedPlaybackSeconds);
        new VoyageStorage(SavePath, chart).Save(new(player, boat, chart.HomeBerth.Id, environment));
    }

    private void WriteSettings()
    {
        using var config = new ConfigFile();
        config.SetValue("quality", "offshore_beam", (int)LighthouseBeacon.BeamQuality.Economy);
        Require(config.Save(ConfigPath) == Error.Ok, "Cannot write the isolated lighthouse settings.");
    }

    private void IsolateSettings(Node node)
    {
        if (node is SettingsPanel settings) settings.ConfigPath = ConfigPath;
    }

    private async Task WaitForHelm()
    {
        var timer = Stopwatch.StartNew();
        while (Game.Voyage.IsPlacing || !Player.HasControlInput)
        {
            if (timer.Elapsed > PlacementTimeout) throw new TimeoutException("Could not resume the saved offshore helm.");
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        Require(Player.Piloting && Game.Voyage.Origin != Vector2.Zero &&
            Math.Abs(Game.Voyage.GlobalPlayerPosition.Z - OpenSeaNorthing) < 5,
            "The voyage did not resume at the saved offshore position in a rebased world.");
    }

    private void RequireSummitDeferred() => Require(Station.Beacon == null &&
        Station.GetNodeOrNull<InstancePlaceholder>(WindowStationRegions.SummitPath) != null,
        "The nearby tower scene must remain deferred when loading at sea.");

    private OffshoreBeam CheckOpeningSignal()
    {
        Require(Station.Clock.PlaybackSeconds >= SavedPlaybackSeconds && Station.Clock.Hour < 0.1,
            "Offshore resume did not restore the voyage clock before enabling input.");
        Require(Station.Clock.SetRateMultiplier(0) == Error.Ok, "Cannot hold the restored lighthouse phase.");
        var beam = Station.Ocean.Atmosphere.CaptureOffshore();
        Require(beam.Active && !beam.HasLanternGeometry && beam.ResolutionDivisor == (int)LighthouseBeacon.BeamQuality.Economy,
            "The controllable offshore voyage must have a lighthouse signal at the saved graphics quality.");
        var range = Player.Lens.GlobalPosition.DistanceTo(beam.LanternCenter);
        Require(range is > 1400 and < 1500, $"The lighthouse did not follow the floating origin. Range: {range:F1} m.");
        return beam;
    }

    private async Task CheckHandoff(OffshoreBeam opening)
    {
        var signal = Station.BeaconSignal;
        Require(Station.RequestFacility(WindowStationRegions.SummitPath), "Cannot request the physical tower.");
        var timer = Stopwatch.StartNew();
        while (Station.Beacon == null)
        {
            if (timer.Elapsed > PlacementTimeout) throw new TimeoutException("The requested tower did not mount.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
        var connected = Station.Ocean.Atmosphere.CaptureOffshore();
        Require(ReferenceEquals(signal, Station.Beacon.Signal) && connected.Active && connected.HasLanternGeometry &&
            connected.ResolutionDivisor == opening.ResolutionDivisor &&
            connected.Position.DistanceTo(opening.Position) < HandoffPositionTolerance &&
            connected.FaceDirection(0).Dot(opening.FaceDirection(0)) > 0.9999f,
            "The physical tower must adopt the resident signal without resetting its optics or phase.");
        Station.BeaconPowered = false;
        Require(!Station.Ocean.Atmosphere.CaptureOffshore().Active, "Turning off the light did not extinguish the connected beam.");
        GD.Print("Offshore resume kept its resident light and attached the detailed optics at the same phase.");
    }

    private async Task CheckRenderedSignal(OffshoreBeam opening)
    {
        await NextDraw();
        var water = (ShaderMaterial)Station.Ocean.Sea.MaterialOverride;
        Require(water.GetShaderParameter(OffshoreBeam.LensKey).AsVector4().W > 0,
            "The first controllable offshore frame has no lighthouse signal.");
        GD.Print($"Offshore helm and rendered light ready at {Time.GetTicksMsec()} ms.");
        var camera = (Camera3D)Player.Lens.Duplicate();
        Game.AddChild(camera);
        camera.MakeCurrent();
        await CheckContrast(camera, Player.Lens.GlobalPosition, opening.LanternCenter);
        var nearshore = opening.LanternCenter + Vector3.Forward * NearshoreTestRange;
        nearshore.Y = Player.Lens.GlobalPosition.Y;
        await CheckContrast(camera, nearshore, opening.LanternCenter);
    }

    private async Task CheckContrast(Camera3D camera, Vector3 eye, Vector3 lantern)
    {
        camera.LookAtFromPosition(eye, lantern, Vector3.Up);
        Station.BeaconPowered = true;
        var lit = await LanternRed();
        Station.BeaconPowered = false;
        var dark = await LanternRed();
        RequireSummitDeferred();
        float range = eye.DistanceTo(lantern);
        Require(lit >= dark + SignalContrast, $"Lamp contrast at {range:F0} m was too small. Lit: {lit:F3}, dark: {dark:F3}.");
        GD.Print($"At {range:F0} m the lantern red channel was {lit:F3} lit and {dark:F3} powered off.");
    }

    private async Task<float> LanternRed()
    {
        for (int frame = 0; frame < RenderSettlingFrames; frame++) await NextDraw();
        using var image = SdrReferenceCapture.Read(Root);
        var center = image.GetSize() / 2;
        float red = 0;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                red += image.GetPixelv(center + new Vector2I(dx, dy)).R;
        return red / 9;
    }

    private async Task NextDraw() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
