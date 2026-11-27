using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class StationSmoke : AsyncSceneTest
{
    public const float SurfaceTolerance = 0.02f;
    public const int SampleFrames = 40;
    public const float StairWalkRadius = 2.7f;
    public const float StairLookahead = 0.12f;
    private const float StairTimingAllowance = 1.5f;
    private int _failures = 0;

    protected override async Task RunTest()
    {
        using var log = new RuntimeDebugLog();
        var visit = StationCameraFixture.Create();
        Root.AddChild(visit);
        var console = StationConsoleFixture.AddTo(visit, log);
        var station = visit.Station;
        Check(station.Ocean.ControlMode == WeatherControlMode.Automatic, "An ordinary patrol station must start automatic weather.");
        await VerifyTimeAndLight(visit, console);
        await VerifyBuoy(station);
        await VerifyTideOnRock(station);
        VerifyShelter(visit);
        var walker = visit.AddWalker();
        await VerifyDoorway(visit, walker);
        await VerifySpiralStair(visit, walker);
        VerifyMovingStoneReflectionFrame(station);
        VerifyWeatherControls(station, console);
        VerifyWeatherPrograms(station.Ocean, console);
        VerifyConsoleReopen(station, console);
        VerifySeaControls(visit, console);
        VerifyFixtureCatalog(station);
        VerifyInputs();
        visit.QueueFree();
        await ToSignal(visit, Node.SignalName.TreeExited);
        GD.Print(string.Format("Station smoke test finished with {0} failure(s).", _failures));
        Quit(_failures > 0 ? 1 : 0);
    }

    private async Task VerifyTimeAndLight(StationCameraFixture visit, RuntimeDebugConsole console)
    {
        var station = visit.Station;
        console.ShowPanel(DebugTimePanel.Id);
        var slider = StationConsoleFixture.Widget<HSlider>(console, "ClockRateSlider");
        await StationConsoleFixture.Reveal(this, slider);
        VerifyDaylight(station, console, slider);
        VerifyDaylightEditor(station.Clock, console);
        await VerifyEnvironmentPlayback(station);
        await VerifyStoryTimeHold(station, console);
    }

    private void VerifyMovingStoneReflectionFrame(WatchStation station)
    {
        var island = station.GetNode<WindowStationIsland>("BasaltIsland");
        var stair = island.GetNode<MeshInstance3D>("StationStructures/SummitPath");
        var stone = (ShaderMaterial)stair.MaterialOverride;
        var original = station.Transform;
        var localPoint = island.Layout["summit_route"].AsVector3Array()[1];
        station.Transform = new Transform3D(new Basis(Vector3.Up, 0.4f), new Vector3(73, 4, 28)) * original;
        island.ForceUpdateTransform();
        var frame = stone.GetShaderParameter("stone_coast_from_world").AsTransform3D();
        var error = (frame * island.ToGlobal(localPoint)).DistanceTo(localPoint);
        station.Transform = original;
        island.ForceUpdateTransform();
        GD.Print($"Relocated island reflection survey error: {error:F4} m.");
        Check(error < 0.001f, "The stone reflection survey stayed behind when the station moved.");
    }

    private void VerifyDaylight(WatchStation station, RuntimeDebugConsole console, HSlider slider)
    {
        var clock = station.Clock;
        Check(Mathf.Abs(clock.Hour - 12.0f) < 0.01f, "Arrivals must be at solar noon.");
        var noon = clock.SunDirection();
        Check(noon.Y > 0.0f && noon.Z > 0.0f, "The noon sun must be above the southern horizon.");
        VerifyClockDrag(clock, slider);
        VerifyClockRates(clock, console, slider);
        Check(clock.SunDirection().Y < 0.0f, "The midnight sun must be below the horizon.");
        VerifyLampControls(station, console);
        Check(clock.SetHour(-1.0f) == Error.InvalidParameter, "Invalid clock hours must be rejected.");
        clock.SetHour(12.0f);
    }

    private void VerifyClockDrag(IslandClock clock, HSlider slider)
    {
        var rect = slider.GetGlobalRect();
        var left = new Vector2(rect.Position.X + 1, rect.GetCenter().Y);
        var right = new Vector2(rect.End.X - 1, left.Y);
        using var click = new InputEventMouseButton { Position = left, GlobalPosition = left,
            ButtonIndex = MouseButton.Left, ButtonMask = MouseButtonMask.Left, Pressed = true };
        Root.PushInput(click, true);
        double paused = clock.Hour;
        clock._Process(3.75);
        Check(clock.RateMultiplier == 0 && clock.Hour == paused, "Left stop must pause island time.");
        using var drag = new InputEventMouseMotion { Position = rect.GetCenter(), GlobalPosition = rect.GetCenter(),
            ButtonMask = MouseButtonMask.Left };
        Root.PushInput(drag, true);
        Check(clock.RateMultiplier > 1 && clock.RateMultiplier < 20, "Dragging must apply a low-range speed before release.");
        drag.Position = drag.GlobalPosition = right;
        Root.PushInput(drag, true);
        click.Position = click.GlobalPosition = right;
        click.ButtonMask = 0;
        click.Pressed = false;
        Root.PushInput(click, true);
        Check(clock.RateMultiplier == IslandClock.MaxRate, "Right stop must select the maximum speed.");
    }

    private void VerifyClockRates(IslandClock clock, RuntimeDebugConsole console, HSlider slider)
    {
        var number = StationConsoleFixture.Widget<SpinBox>(console, "ClockRate");
        foreach (double multiplier in new[] { 0.1, 0.5, 1, 2, 7.5, IslandClock.MaxRate })
        {
            number.Value = multiplier;
            Check(Mathf.IsEqualApprox(clock.RateMultiplier, multiplier), "Numeric clock control lost its multiplier.");
            clock.SetHour(23);
            clock._Process(IslandClock.DaySeconds / IslandClock.HoursPerDay / multiplier);
            Check(Mathf.IsZeroApprox(clock.Hour), "Clock rate or midnight wrap is incorrect.");
        }
        clock.SetRateMultiplier(10);
        console._Process(StationConsoleFixture.RefreshSeconds);
        Check(number.Value == 10 && slider.Ratio > 0 && slider.Ratio < 1, "The controls must follow external rate changes.");
        foreach (double invalid in new[] { -0.1, IslandClock.MaxRate + 0.1, double.NaN, double.PositiveInfinity })
            Check(clock.SetRateMultiplier(invalid) == Error.InvalidParameter && clock.RateMultiplier == 10,
                "An invalid multiplier changed the clock.");
        StationConsoleFixture.Press(console, "StandardRate");
        Check(clock.RateMultiplier == IslandClock.StandardRate && number.Value == IslandClock.StandardRate,
            "Reset did not restore standard time.");
    }

    private void VerifyLampControls(WatchStation station, RuntimeDebugConsole console)
    {
        var beacon = station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        StationConsoleFixture.Toggle(console, "BeaconPower", false);
        Check(!beacon.Powered && !beacon.GetNode<MeshInstance3D>("Beam").IsVisibleInTree()
            && !beacon.GetNode<MeshInstance3D>("LensAperture").IsVisibleInTree(), "Blackout left the beam or lens aperture lit.");
        station.SetWeather(WatchStation.SeaState.Squall);
        station.Clock.SetHour(14.0f);
        station.SetWeather(WatchStation.SeaState.BlueHour);
        Check(!beacon.Powered && station.Clock.Hour == 14.0f, "Weather or time overrode the keeper.");
        StationConsoleFixture.Toggle(console, "BeaconPower", true);
        Check(beacon.GetNode<SpotLight3D>("Projector/LowerSpill").IsVisibleInTree(), "Lower spill did not return.");
    }

    private readonly record struct EnvironmentSample(double Hour, float Cloud, float Wave, float Grass, Basis Beam, AirConditions Air);

    private static EnvironmentSample ReadEnvironment(WatchStation station)
    {
        var weather = station.Ocean;
        var sky = weather.GetNode<MaritimeLight>("MaritimeAir").Clouds;
        var water = (ShaderMaterial)weather.GetNode<Ocean>("Sea").MaterialOverride;
        var grass = station.GetNode<GeometryInstance3D>("BasaltIsland/CoastalHabitat/PineSites/HeadlandPine/Crown");
        var beacon = station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        return new(station.Clock.Hour, sky.GetShaderParameter("cloud_clock").AsSingle(),
            water.GetShaderParameter("wave_clock").AsSingle(), grass.GetInstanceShaderParameter("environment_seconds").AsSingle(),
            beacon.GlobalBasis, weather.Conditions);
    }

    private async Task VerifyEnvironmentPlayback(WatchStation station)
    {
        var clock = station.Clock;
        clock.SetRateMultiplier(0);
        station.SetWeather(WatchStation.SeaState.Squall);
        var start = ReadEnvironment(station);
        await CheckPausedEnvironment(station, start);
        clock.SetRateMultiplier(20);
        for (int i = 0; i < 6; i++) await ToSignal(this, SignalName.ProcessFrame);
        var fast = ReadEnvironment(station);
        double elapsed = (fast.Hour - start.Hour) * IslandClock.DaySeconds / IslandClock.HoursPerDay;
        Check(Math.Abs(fast.Wave - start.Wave - elapsed) < 0.001 && Math.Abs(fast.Grass - start.Grass - elapsed) < 0.001
            && fast.Cloud >= start.Cloud + elapsed * 0.99 && fast.Air.RainRate > start.Air.RainRate
            && station.Ocean.Rain.SpeedScale == 20 && !fast.Beam.IsEqualApprox(start.Beam), $"Environmental clocks lost sync: elapsed {elapsed:F4}, waves {fast.Wave - start.Wave:F4}, " +
            $"grass {fast.Grass - start.Grass:F4}, clouds {fast.Cloud - start.Cloud:F4}, rain {start.Air.RainRate:F2}->{fast.Air.RainRate:F2}, " +
            $"rain speed {station.Ocean.Rain.SpeedScale}, beam moved {!fast.Beam.IsEqualApprox(start.Beam)}.");
        CheckAmbientAudio(station, false);
        clock.SetRateMultiplier(0);
        await CheckPausedEnvironment(station, fast);
        clock.SetRateMultiplier(1);
        station.SetWeather(WatchStation.SeaState.BlueHour);
    }

    private async Task CheckPausedEnvironment(WatchStation station, EnvironmentSample held)
    {
        for (int i = 0; i < 4; i++) await ToSignal(this, SignalName.ProcessFrame);
        Check(ReadEnvironment(station) == held && station.Ocean.Rain.SpeedScale == 0,
            "Clouds, sea, beacon and weather transitions must freeze together.");
        CheckAmbientAudio(station, true);
    }

    private void CheckAmbientAudio(WatchStation station, bool paused)
    {
        if (DisplayServer.GetName() == "headless") return;
        var surf = station.GetNode<AudioStreamPlayer>("Soundscape/Surf");
        var wind = station.GetNode<AudioStreamPlayer>("Soundscape/Wind");
        Check(surf.StreamPaused == paused && wind.StreamPaused == paused && surf.PitchScale == 1 && wind.PitchScale == 1,
            "Environmental audio should pause at zero and keep its natural pitch during fast-forward.");
    }

    private async Task VerifyBuoy(WatchStation station)
    {
        Node3D hull = station.GetNode<Node3D>("Harbour/WarningBuoy/FloatingHull");
        var coast = new Vector2(hull.GlobalPosition.X, hull.GlobalPosition.Z);
        var first = station.SeaHeightAt(coast);
        var travel = 0.0f;
        for (int frame = 0; frame < SampleFrames; frame++)
        {
            await ToSignal(this, SceneTree.SignalName.ProcessFrame);
            var height = station.SeaHeightAt(coast);
            travel = Mathf.Max(travel, Mathf.Abs(height - first));
            Check(Mathf.Abs(hull.GlobalPosition.Y - height) < SurfaceTolerance, "Buoy detached from the wave surface.");
        }
        Check(travel > SurfaceTolerance, "The blue-hour water surface must move over time.");
    }

    private async Task VerifyTideOnRock(WatchStation station)
    {
        var coast = station.GetNode<WindowStationIsland>("BasaltIsland");
        var face = GetNodesInGroup("coastal_wet_receiver").OfType<MeshInstance3D>().First(coast.IsAncestorOf);
        var film = (ShaderMaterial)face.MaterialOverride;
        var sea = station.Ocean.Sea;
        const float highWater = 0.9f;
        sea.SetTideLevel(highWater);
        for (int frame = 0; frame < 3; frame++) await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        Check(Mathf.IsEqualApprox(sea.TideLevel, highWater), "The live tide did not reach the survey.");
        if (RenderingServer.GetRenderingDevice() != null)
            Check(film.GetShaderParameter("coastal_wet_enabled").AsBool() &&
                Mathf.IsEqualApprox(film.GetShaderParameter("coastal_tide_level").AsSingle(), highWater),
                "The shoreline film did not follow the live tide.");
        sea.ResumeClockTide();
    }

    private void VerifyShelter(StationCameraFixture visit)
    {
        foreach (ObservationPoint point in visit.Viewpoints.GetChildren())
        {
            visit.Frame(point);
            Check(visit.Camera.GlobalPosition.IsEqualApprox(point.EyePosition()), "Invalid camera mount for " + point.Title);
            Check(visit.Station.Shelter.Encloses(point.EyePosition()) == point.Enclosed, "Unexpected shelter at " + point.Title);
        }
    }

    private void VerifyWeatherControls(WatchStation station, RuntimeDebugConsole console)
    {
        console.ShowPanel(DebugWeatherPanel.Id);
        var instruments = station.GetNode<Instruments>("Instruments");
        var quarters = station.GetNode<Quarters>("LighthouseSite/Quarters");
        var coffee = (ShaderMaterial)quarters.CoffeeSurface.MaterialOverride;
        var menu = StationConsoleFixture.Widget<MenuButton>(console, "WeatherPresets").GetPopup();
        (WatchStation.SeaState State, WeatherPreset Preset)[] previews =
        [
            (WatchStation.SeaState.Squall, WeatherPreset.Squall),
            (WatchStation.SeaState.DeadCalm, WeatherPreset.DeadCalm),
            (WatchStation.SeaState.BlueHour, WeatherPreset.SeaBreeze),
        ];
        foreach ((var state, var preset) in previews)
        {
            StationConsoleFixture.Replay(console, preset);
            Check(station.Weather == state, "Weather selection did not reach the world.");
            Check(station.Ocean.CurrentWeather == state && instruments.Needle.CurrentWeather == state,
                "Station weather did not reach the sea and calibration needle.");
            Check(coffee.GetShaderParameter("resonating").AsBool() == (state == WatchStation.SeaState.DeadCalm),
                "The watch room coffee did not follow the sea state.");
            Check(previews.All(item => menu.IsItemChecked(menu.GetItemIndex((int)item.Preset)) == (item.Preset == preset)),
                "Weather selector lost sync.");
        }
        Check(station.SetWeather((WatchStation.SeaState)(-1)) == Error.InvalidParameter, "Unknown weather must be rejected.");
    }

    private void VerifyWeatherPrograms(Weather weather, RuntimeDebugConsole console)
    {
        var menu = StationConsoleFixture.Widget<MenuButton>(console, "WeatherPrograms");
        var status = StationConsoleFixture.Widget<Label>(console, "WeatherStatus");
        const int DirectedProcessIndex = 1;
        var process = weather.Processes[DirectedProcessIndex];
        SelectMenuItem(menu, process.DisplayName);
        Check(weather.CurrentProcess == process && weather.ControlMode == WeatherControlMode.Directed
            && status.Text.Contains(process.DisplayName), "Process menu did not direct the live station.");
        StationConsoleFixture.Press(console, "ResumeAutomaticWeather");
        var source = StationConsoleFixture.Widget<Label>(console, "WeatherSource");
        Check(weather.CurrentProcess != null && weather.ControlMode == WeatherControlMode.Automatic
            && source.Text == "自动天气", "Process menu did not hand control back to the scheduler.");
    }

    private void VerifyConsoleReopen(WatchStation station, RuntimeDebugConsole console)
    {
        var clock = station.Clock;
        console.ShowPanel(DebugTimePanel.Id);
        var rate = StationConsoleFixture.Widget<SpinBox>(console, "ClockRate");
        double recorded = rate.Value;
        console.HideConsole();
        clock.PreviewDaylightAt(new TimeOnly(0, 0));
        const double UpdatedRate = 3;
        clock.SetRateMultiplier(UpdatedRate);
        console._Process(StationConsoleFixture.RefreshSeconds);
        Check(rate.Value == recorded, "A hidden console continued refreshing.");
        console.ShowPanel(DebugTimePanel.Id);
        var daylight = StationConsoleFixture.Widget<MenuButton>(console, "DaylightMenu");
        Check(daylight.Text.Contains("00:00") && rate.Value == UpdatedRate,
            "The reopened console did not read current daylight and rate.");
        clock.ClearDaylightPreview();
        clock.SetRateMultiplier(recorded);
        console.ShowPanel(DebugWeatherPanel.Id);
        station.Ocean.SetRainOverride(17);
        console._Process(StationConsoleFixture.RefreshSeconds);
        Check(StationConsoleFixture.Widget<SpinBox>(console, "RainRate").Value == 17,
            "The console did not reflect an external weather change.");
        VerifyAutomaticRecovery(station.Ocean, console);
    }

    private void VerifyAutomaticRecovery(Weather weather, RuntimeDebugConsole console)
    {
        var source = StationConsoleFixture.Widget<Label>(console, "WeatherSource");
        Check(weather.HasAirOverrides && source.Text.Contains("手动覆盖"), "The console did not identify manual weather.");
        StationConsoleFixture.Press(console, "ResumeAutomaticWeather");
        Check(!weather.HasAirOverrides && weather.ControlMode == WeatherControlMode.Automatic,
            "Resume automatic left the wind or rain overridden.");
    }

    private void VerifySeaControls(StationCameraFixture visit, RuntimeDebugConsole console)
    {
        console.ShowPanel(DebugSeaPanel.Id);
        var sea = visit.Station.Ocean.Sea;
        StationConsoleFixture.Toggle(console, "SquareSea", true);
        Check(sea.SquareSeaPreview, "The square-sea action did not reach the station.");
        StationConsoleFixture.Toggle(console, "SquareSea", false);
        Check(!sea.SquareSeaPreview, "The square-sea action did not clear the preview.");
        sea.SetSeaState(Vector2.Zero);
        visit.Camera.LookAtFromPosition(new(-80, 9, -55), new(-160, 3, -75));
        var pose = visit.Camera.GlobalTransform;
        StationConsoleFixture.Press(console, "RogueWave");
        Check(sea.SpecialWaves.Active(SpecialWave.RogueWave) && Root.GetCamera3D() == visit.Camera &&
            visit.Camera.GlobalTransform.IsEqualApprox(pose), "The manual wave failed to start without changing the lens.");
        StationConsoleFixture.Press(console, "RogueWave");
        Check(!sea.SpecialWaves.Active(SpecialWave.RogueWave), "The manual wave did not stop.");
    }

    private void VerifyFixtureCatalog(WatchStation station)
    {
        const string id = "smoke_fixture";
        var fixture = new Marker3D { Name = "CatalogProbe" };
        fixture.SetMeta(WatchStation.FixtureKey, id);
        station.AddChild(fixture);
        Check(station.IndexFixtures() == Error.Ok && station.RequireFixture<Marker3D>(id) == fixture,
            "A new fixture must be available after reindexing.");
        var duplicate = new Marker3D { Name = "DuplicateCatalogProbe" };
        duplicate.SetMeta(WatchStation.FixtureKey, id);
        station.AddChild(duplicate);
        GD.Print("Checking that the catalog rejects an intentional duplicate fixture_id.");
        Check(station.IndexFixtures() == Error.InvalidData && station.RequireFixture(id) == fixture,
            "A duplicate must leave the last valid fixture catalog available.");
        duplicate.Free();
        fixture.Reparent(Root);
        bool rejected = false;
        try { station.RequireFixture(id); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "A moved fixture must leave its previous station's lookup scope.");
        fixture.Free();
        Check(station.IndexFixtures() == Error.Ok, "A repaired fixture catalog must be accepted.");
    }

    private async Task VerifyDoorway(StationCameraFixture visit, SurveyWalker walker)
    {
        var entrance = visit.Station.GetNode<Node3D>("LighthouseSite/Lighthouse/EntryPorch/Entrance");
        const float EntryEyeHeight = 1.95f, DoorStandoff = 1f;
        var eye = entrance.ToGlobal(new Vector3(0, EntryEyeHeight, DoorStandoff));
        var target = entrance.ToGlobal(new Vector3(0, EntryEyeHeight, 0));
        var direction = (target - eye).Slide(Vector3.Up).Normalized();
        visit.Camera.LookAtFromPosition(eye, target);
        walker.PlaceEye(eye);
        await WalkFrames(visit.Camera, walker, Vector3.Zero, 30);
        Check(walker.IsOnFloor(), "The walker must land on the lighthouse apron.");
        await WalkFrames(visit.Camera, walker, direction, 90);
        Check(visit.Station.Shelter.Encloses(walker.EyePosition()), "A walker must be able to enter through the south door.");
    }

    private async Task WalkFrames(Camera3D camera, SurveyWalker walker, Vector3 direction, int frames)
    {
        for (int tick = 0; tick < frames; tick++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            walker.Step(direction, false, 1f / Engine.PhysicsTicksPerSecond);
            camera.GlobalPosition = walker.EyePosition();
        }
    }

    private void VerifyInputs()
    {
        foreach (var action in new Godot.Collections.Array<string>
        {
            "survey_forward",
            "survey_back",
            "survey_left",
            "survey_right",
            "survey_rise",
            "survey_descend",
            "survey_fast"
        })
        {
            Check(InputMap.ActionGetEvents(action).Count != 0, "Missing movement binding for " + action);
        }
    }

    private async Task VerifySpiralStair(StationCameraFixture visit, SurveyWalker body)
    {
        Node3D quarters = visit.Station.GetNode<Node3D>("LighthouseSite/Quarters");
        Node3D landing = quarters.GetNode<Node3D>("LanternControls");
        body.GlobalPosition = quarters.ToGlobal(new Vector3(StairWalkRadius, 0.12f, 0));
        body.Velocity = Vector3.Zero;
        var radius = quarters.GlobalBasis.X.Length() * StairWalkRadius;
        var twoFlights = 2f * Mathf.Tau * radius + landing.GlobalPosition.Y - body.GlobalPosition.Y;
        int budget = Mathf.CeilToInt(twoFlights / body.WalkingSpeed * StairTimingAllowance * Engine.PhysicsTicksPerSecond);
        for (int tick = 0; tick < budget; tick++)
        {
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
            var foot = quarters.ToLocal(body.GlobalPosition);
            var angle = Mathf.Atan2(foot.Z, foot.X) + StairLookahead;
            var step = new Vector3(Mathf.Cos(angle) * StairWalkRadius, foot.Y, Mathf.Sin(angle) * StairWalkRadius);
            body.Step(quarters.ToGlobal(step) - body.GlobalPosition, false, 1.0f / Engine.PhysicsTicksPerSecond);
            if (body.GlobalPosition.Y >= landing.GlobalPosition.Y - SurfaceTolerance)
                return;
        }
        Check(false, "The same walker must be able to climb both flights to the lantern.");
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            _failures += 1;
            GD.PushError(message);
        }
    }
}

internal static class StationConsoleFixture
{
    internal const double RefreshSeconds = 0.25;

    internal static RuntimeDebugConsole AddTo(StationCameraFixture visit, RuntimeDebugLog log)
    {
        var console = new RuntimeDebugConsole();
        visit.AddChild(console);
        var state = new DebugConsoleState(() => false, () => "站点镜头", visit.Station.Clock, visit.Station.Ocean);
        console.Bind(state, log, actions => DebugEnvironmentPanels.Register(visit.Station, actions));
        return console;
    }

    internal static T Widget<T>(RuntimeDebugConsole console, string name) where T : Control =>
        console.FindChild(name, recursive: true, owned: false) as T
            ?? throw new InvalidOperationException($"Missing {typeof(T).Name} control {name}.");

    internal static void Replay(RuntimeDebugConsole console, WeatherPreset preset)
    {
        var selector = Widget<MenuButton>(console, "WeatherPresets");
        if (!selector.IsVisibleInTree() || selector.Disabled)
            throw new InvalidOperationException("Weather selection is unavailable.");
        var menu = selector.GetPopup();
        if (menu.GetItemIndex((int)preset) < 0) throw new ArgumentOutOfRangeException(nameof(preset));
        menu.EmitSignal(PopupMenu.SignalName.IdPressed, (long)preset);
    }

    internal static void Press(RuntimeDebugConsole console, string name) =>
        Widget<BaseButton>(console, name).EmitSignal(BaseButton.SignalName.Pressed);

    internal static void Toggle(RuntimeDebugConsole console, string name, bool pressed) =>
        Widget<BaseButton>(console, name).ButtonPressed = pressed;

    internal static async Task Reveal(SceneTree scene, Control control)
    {
        await scene.ToSignal(scene, SceneTree.SignalName.ProcessFrame);
        for (Node parent = control.GetParent(); parent != null; parent = parent.GetParent())
            if (parent is ScrollContainer scroll) scroll.EnsureControlVisible(control);
        await scene.ToSignal(scene, SceneTree.SignalName.ProcessFrame);
    }
}
