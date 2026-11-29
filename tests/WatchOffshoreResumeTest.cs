using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
    private const float DriveResponse = 0.9f;
    private const ulong StreamingObservationMs = 10000;
    private static readonly TimeSpan PlacementTimeout = TimeSpan.FromMinutes(2);
    private string ConfigPath => SavePath + ".cfg";
    private bool HasGraphics => RenderingServer.GetRenderingDevice() != null;
    private bool _traceRender;
    private int _submissions;
    private bool _heldThrottle;
    private bool _openedAtHelm;
    private ulong _firstHelmDraw;

    protected override async Task RunTest()
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        var args = OS.GetCmdlineUserArgs();
        bool quay = args.Contains("--quay");
        _traceRender = args.Contains("--render-stages");
        if (!quay) WriteVoyage();
        WriteSettings();
        StartProbes();
        try
        {
            await OpenFromStartup(waitForHome: quay);
            if (quay) await ReportQuay();
            else await CheckOffshore(args.Contains("--timing-only"), args.Contains("--observe-stream"));
        }
        finally
        {
            StopProbes();
            await ToSignal(this, SignalName.ProcessFrame);
            await ClosePatrol();
            File.Delete(ProjectSettings.GlobalizePath(ConfigPath));
        }
        Quit();
    }

    private void StartProbes()
    {
        NodeAdded += IsolateSettings;
        SceneChanged += ReportAssembly;
        if (!HasGraphics) return;
        RenderingServer.FramePreDraw += ReportSubmission;
        RenderingServer.FramePostDraw += RecordHelmDraw;
    }

    private void StopProbes()
    {
        NodeAdded -= IsolateSettings;
        SceneChanged -= ReportAssembly;
        if (!HasGraphics) return;
        RenderingServer.FramePreDraw -= ReportSubmission;
        RenderingServer.FramePostDraw -= RecordHelmDraw;
        if (_heldThrottle) SendThrottle(false);
    }

    private async Task CheckOffshore(bool timingOnly, bool observeStream)
    {
        if (!timingOnly) Require(_openedAtHelm, "The official open-water launch must assemble at the helm with the shore deferred.");
        await WaitForHelm();
        GD.Print($"Offshore placement observed_ms={Time.GetTicksMsec()}");
        RequireSummitDeferred();
        var opening = CheckOpeningSignal();
        if (HasGraphics) await CheckFirstDraw();
        await DriveBoat();
        if (HasGraphics && observeStream) await ObserveStream();
        if (timingOnly) return;
        if (HasGraphics) await CheckRenderedSignal(opening);
        else
        {
            await CheckHandoff(opening);
            await CheckMooringRecovery();
        }
    }

    private void ReportAssembly()
    {
        if (CurrentScene is not Main main) return;
        GD.Print($"Startup scene_ready_ms={Time.GetTicksMsec()} pending_placement={main.Voyage.IsPlacing}");
        _openedAtHelm = main.Player.Piloting && OpenWaterScene(main);
        if (_traceRender && HasGraphics) AddRenderMarkers(main.Player.Lens);
    }

    private void ReportSubmission()
    {
        if (CurrentScene is not Main main || _submissions >= (_traceRender ? 3 : 1)) return;
        GD.Print($"Startup submit={++_submissions} engine_ms={Time.GetTicksMsec()} pending_placement={main.Voyage.IsPlacing} " +
            $"at_helm={main.Player.Piloting} sectors={main.Voyage.GetNode<VoyageStreaming>("Sectors").Metrics.Installed}");
    }

    private void RecordHelmDraw()
    {
        if (_firstHelmDraw != 0 || CurrentScene is not Main main || !main.Player.Piloting || !main.Player.HasControlInput)
            return;
        _firstHelmDraw = Time.GetTicksMsec();
        GD.Print($"Offshore first_control_draw_ms={_firstHelmDraw}");
        SendThrottle(true);
    }

    private static bool OpenWaterScene(Main main)
    {
        var station = main.Station;
        return !main.Voyage.IsPlacing && main.Voyage.GetNode<VoyageStreaming>("Sectors").GetChildCount() == 0 &&
            !station.GetNode<Node3D>("BasaltIsland/Geology").Visible && !station.GetNode<Node3D>("Weather/Horizon").Visible;
    }

    private async Task ReportQuay()
    {
        if (HasGraphics) await NextDraw();
        Require(Player.HasControlInput && !Player.Piloting, "The quay control fixture did not start on foot.");
        GD.Print($"Quay control_ready_ms={Time.GetTicksMsec()}");
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private static void AddRenderMarkers(Camera3D camera)
    {
        var effects = new Godot.Collections.Array<CompositorEffect>();
        foreach (var effect in camera.Compositor.CompositorEffects)
        {
            effects.Add(new RenderMarker { EffectCallbackType = effect.EffectCallbackType, Label = $"{effect.GetType().Name} begin" });
            effects.Add(effect);
            effects.Add(new RenderMarker { EffectCallbackType = effect.EffectCallbackType, Label = $"{effect.GetType().Name} end" });
        }
        effects.Insert(0, new RenderMarker { EffectCallbackType = CompositorEffect.EffectCallbackTypeEnum.PreOpaque, Label = "PreOpaque" });
        camera.Compositor = new Compositor { CompositorEffects = effects };
    }

    private partial class RenderMarker : CompositorEffect
    {
        internal string Label { get; set; }
        private int _draws;

        public override void _RenderCallback(int stage, RenderData data)
        {
            if (_draws >= 3) return;
            GD.Print($"Startup render_draw={++_draws} render_stage={stage} {Label} engine_ms={Time.GetTicksMsec()}");
        }
    }

    private async Task DriveBoat()
    {
        if (!_heldThrottle) SendThrottle(true);
        try
        {
            var timer = Stopwatch.StartNew();
            while (Game.Voyage.Boat.WakeInput.Throttle < DriveResponse)
            {
                if (timer.Elapsed > PlacementTimeout) throw new TimeoutException("The restored launch did not respond to W.");
                await ToSignal(this, SignalName.PhysicsFrame);
            }
            GD.Print($"Offshore throttle_input_ms={Time.GetTicksMsec()}");
        }
        finally
        {
            SendThrottle(false);
        }
    }

    private void SendThrottle(bool pressed)
    {
        _heldThrottle = pressed;
        using var input = new InputEventKey { PhysicalKeycode = Key.W, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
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

    private async Task CheckMooringRecovery()
    {
        Game.GetNode<ConfirmationDialog>("%ConfirmRecovery").EmitSignal(AcceptDialog.SignalName.Confirmed);
        var timer = Stopwatch.StartNew();
        while (Game.Voyage.IsPlacing)
        {
            if (timer.Elapsed > PlacementTimeout) throw new TimeoutException("The deferred harbour did not restore the safe berth.");
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        var home = Game.Voyage.Chart.HomeBerth;
        Require(!Player.Piloting && Game.Voyage.Boat.Mooring == BoatMooring.Tied &&
            Player.GlobalPosition.DistanceTo(home.Land) < 0.7f && Station.GetNode<Harbour>("Harbour").Visible,
            "A safe-berth return must restore the near harbour, tied boat, and land position.");
    }

    private async Task CheckFirstDraw()
    {
        if (_firstHelmDraw == 0) await NextDraw();
        var water = (ShaderMaterial)Station.Ocean.Sea.MaterialOverride;
        Require(water.GetShaderParameter(OffshoreBeam.LensKey).AsVector4().W > 0,
            "The first controllable offshore frame has no lighthouse signal.");
    }

    private async Task ObserveStream()
    {
        ulong previous = Time.GetTicksMsec(), longest = 0, deadline = previous + StreamingObservationMs;
        var geology = Station.GetNode<Node3D>("BasaltIsland/Geology");
        do
        {
            await NextDraw();
            ulong now = Time.GetTicksMsec();
            if (now - previous > longest)
            {
                longest = now - previous;
                if (_traceRender && longest >= 200)
                    GD.Print($"Offshore new_draw_gap_ms={longest} frame_end_ms={now} island_visible={geology.Visible}");
            }
            previous = now;
        } while (previous < deadline);
        Require(geology.Visible && !Station.GetNode<Harbour>("Harbour").Visible && Player.HasControlInput,
            "The visible island must arrive in play while the distant harbour stays deferred.");
        GD.Print($"Offshore stream ended_ms={previous} longest_draw_gap_ms={longest}");
    }

    private async Task CheckRenderedSignal(OffshoreBeam opening)
    {
        var camera = (Camera3D)Player.Lens.Duplicate();
        Game.AddChild(camera);
        camera.MakeCurrent();
        await CheckContrast(camera, Player.Lens.GlobalPosition, opening.LanternCenter);
        var nearshore = opening.LanternCenter + Vector3.Forward * NearshoreTestRange;
        nearshore.Y = Player.Lens.GlobalPosition.Y;
        await CheckContrast(camera, nearshore, opening.LanternCenter);
        await CheckResidentLaunch(camera);
    }

    private async Task CheckResidentLaunch(Camera3D camera)
    {
        var weather = Station.Ocean;
        weather.StartCloudWall(-2600f, seed: 73);
        Station.BeaconPowered = true;
        var beam = weather.Atmosphere.CaptureOffshore();
        Require(beam.Active && !beam.HasLanternGeometry && weather.CloudWallCoverAt(beam.Position) >= 0.99f,
            "The mature wall must cover the active resident light.");
        var axis = beam.FaceDirection(0);
        var eye = beam.Position + axis.Cross(Vector3.Up) * NearshoreTestRange + axis * 44f + Vector3.Up * 10f;
        camera.LookAtFromPosition(eye, beam.Position + axis * 38f, Vector3.Up);
        using var lit = await ReadSettledFrame();
        Station.BeaconPowered = false;
        using var dark = await ReadSettledFrame();
        RequireSummitDeferred();
        if (OS.GetCmdlineUserArgs().Contains("--capture")) SaveResidentLaunch(lit, dark);
        float minimum = float.PositiveInfinity;
        foreach (float run in new[] { 12f, 30f, 65f })
        {
            var pixel = (Vector2I)camera.UnprojectPosition(beam.Position + axis * run).Round();
            float contrast = MeanRed(lit, pixel) - MeanRed(dark, pixel);
            GD.Print($"Resident shaft at {run:F0} m from the lens: SDR red contrast {contrast:F3}.");
            minimum = Mathf.Min(minimum, contrast);
        }
        Require(minimum >= SignalContrast, "The resident beam left a dark gap beyond the lamp under the cloud wall.");
    }

    private static void SaveResidentLaunch(Image lit, Image dark)
    {
        if (lit.SavePng("res://.godot/resident-shaft-lit.png") != Error.Ok ||
            dark.SavePng("res://.godot/resident-shaft-dark.png") != Error.Ok)
            throw new IOException("Cannot save the resident lighthouse comparison.");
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
        using var image = await ReadSettledFrame();
        return MeanRed(image, image.GetSize() / 2);
    }

    private async Task<Image> ReadSettledFrame()
    {
        for (int frame = 0; frame < RenderSettlingFrames; frame++) await NextDraw();
        return SdrReferenceCapture.Read(Root);
    }

    private static float MeanRed(Image image, Vector2I center)
    {
        float red = 0;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                red += image.GetPixelv(center + new Vector2I(dx, dy)).R;
        return red / 9;
    }

    private async Task NextDraw() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
