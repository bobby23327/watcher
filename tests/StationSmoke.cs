using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class StationSmoke : AsyncSceneTest
{
    public static readonly PackedScene Survey = GD.Load<PackedScene>("res://survey/island_survey.tscn");
    public const float SurfaceTolerance = 0.02f;
    public const int SampleFrames = 40;
    public const float StairWalkRadius = 2.7f;
    public const float StairLookahead = 0.12f;
    private const float StairTimingAllowance = 1.5f;
    private int _failures = 0;

    protected override async Task RunTest()
    {
        var survey = Survey.Instantiate<global::Survey>();
        Root.AddChild(survey);
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        WatchStation station = survey.GetNode<WatchStation>("WatchStation");
        Check(station.Ocean.ControlMode == WeatherControlMode.Automatic, "An ordinary patrol station must start automatic weather.");
        VerifyDaylight(survey);
        VerifyDaylightEditor(survey);
        await VerifyEnvironmentPlayback(survey);
        await VerifyStoryTimeHold(survey);
        await VerifyBuoy(station);
        await VerifyTideOnRock(station);
        await VerifyShelter(survey);
        await VerifyWalkEditor(survey);
        await VerifyDoorway(survey);
        await VerifySpiralStair(survey);
        VerifyMovingStoneReflectionFrame(station);
        VerifyWeatherControls(survey);
        VerifyWeatherPrograms(survey);
        VerifyDisplayReplacement(survey);
        VerifyFixtureCatalog(station);
        VerifyInputs();
        await VerifyDivingEditor(survey);
        survey.QueueFree();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        GD.Print(string.Format("Station smoke test finished with {0} failure(s).", _failures));
        Quit(_failures > 0 ? 1 : 0);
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

    private void VerifyDaylight(Survey survey)
    {
        WatchStation station = survey.Station;
        var clock = station.Clock;
        Check(Mathf.Abs(clock.Hour - 12.0f) < 0.01f, "Arrivals must be at solar noon.");
        var noon = clock.SunDirection();
        Check(noon.Y > 0.0f && noon.Z > 0.0f, "The noon sun must be above the southern horizon.");
        VerifyClockDrag(survey);
        VerifyClockRates(survey);
        Check(clock.SunDirection().Y < 0.0f, "The midnight sun must be below the horizon.");
        VerifyLampControls(survey);
        Check(clock.SetHour(-1.0f) == Error.InvalidParameter, "Invalid clock hours must be rejected.");
        clock.SetHour(12.0f);
    }

    private void VerifyClockDrag(Survey survey)
    {
        var clock = survey.Station.Clock;
        var slider = survey.Display.GetNode<HSlider>("%ClockRateSlider");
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

    private void VerifyClockRates(Survey survey)
    {
        var clock = survey.Station.Clock;
        var number = survey.Display.GetNode<SpinBox>("%ClockRate");
        var slider = survey.Display.GetNode<HSlider>("%ClockRateSlider");
        foreach (double multiplier in new[] { 0.1, 0.5, 1, 2, 7.5, IslandClock.MaxRate })
        {
            number.Value = multiplier;
            Check(Mathf.IsEqualApprox(clock.RateMultiplier, multiplier), "Numeric clock control lost its multiplier.");
            clock.SetHour(23);
            clock._Process(IslandClock.DaySeconds / IslandClock.HoursPerDay / multiplier);
            Check(Mathf.IsZeroApprox(clock.Hour), "Clock rate or midnight wrap is incorrect.");
        }
        clock.SetRateMultiplier(10);
        Check(number.Value == 10 && slider.Ratio > 0.5 && slider.Ratio < 1, "The HUD must follow external rate changes.");
        foreach (double invalid in new[] { -0.1, IslandClock.MaxRate + 0.1, double.NaN, double.PositiveInfinity })
            Check(clock.SetRateMultiplier(invalid) == Error.InvalidParameter && clock.RateMultiplier == 10,
                "An invalid multiplier changed the clock.");
        survey.Display.GetNode<Button>("%StandardRate").EmitSignal(BaseButton.SignalName.Pressed);
        Check(clock.RateMultiplier == IslandClock.StandardRate && number.Value == IslandClock.StandardRate,
            "Reset did not restore standard time.");
    }

    private void VerifyLampControls(Survey survey)
    {
        WatchStation station = survey.Station;
        var beacon = (LighthouseBeacon)station.RequireFixture("lighthouse_beacon");
        survey.Display.EmitSignal("PowerRequested");
        Check(!beacon.Powered && !beacon.GetNode<MeshInstance3D>("Beam").IsVisibleInTree()
            && !beacon.GetNode<MeshInstance3D>("LensAperture").IsVisibleInTree(), "Blackout left the beam or lens aperture lit.");
        station.SetWeather(WatchStation.SeaState.Squall);
        station.Clock.SetHour(14.0f);
        station.SetWeather(WatchStation.SeaState.BlueHour);
        Check(!beacon.Powered && station.Clock.Hour == 14.0f, "Weather or time overrode the keeper.");
        survey.Display.EmitSignal("PowerRequested");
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

    private async Task VerifyEnvironmentPlayback(Survey survey)
    {
        var station = survey.Station;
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

    private async Task VerifyShelter(Survey survey)
    {
        SurveyCamera rig = survey.Rig;
        WatchStation station = survey.GetNode<WatchStation>("WatchStation");
        foreach (ObservationPoint point in survey.Tour.Viewpoints.GetChildren())
        {
            rig.Frame(point);
            Check(rig.Camera.GlobalPosition.IsEqualApprox(point.EyePosition()), "Invalid camera mount for " + point.Title);
            Check(station.Shelter.Encloses(point.EyePosition()) == point.Enclosed, "Unexpected shelter at " + point.Title);
        }
        rig.Frame(survey.Tour.Viewpoints.GetNode<ObservationPoint>("LanternApproach"));
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        rig.ToggleWalk();
        for (int step = 0; step < 30; step++)
        {
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        }
        Check(rig.Walker.IsOnFloor(), "The walker must land on the lighthouse apron.");
    }

    private void VerifyWeatherControls(Survey survey)
    {
        WatchStation station = survey.GetNode<WatchStation>("WatchStation");
        FieldDisplay hud = survey.Display;
        var instruments = station.GetNode<Instruments>("Instruments");
        var quarters = station.GetNode<Quarters>("LighthouseSite/Quarters");
        var coffee = (ShaderMaterial)quarters.CoffeeSurface.MaterialOverride;
        foreach (WatchStation.SeaState state in new Godot.Collections.Array<WatchStation.SeaState> { WatchStation.SeaState.Squall, WatchStation.SeaState.DeadCalm, WatchStation.SeaState.BlueHour })
        {
            hud.EmitSignal("WeatherRequested", (int)state);
            Check(station.Weather == state, "Weather selection did not reach the world.");
            Check(station.Ocean.CurrentWeather == state && instruments.Needle.CurrentWeather == state,
                "Station weather did not reach the sea and calibration needle.");
            Check(coffee.GetShaderParameter("resonating").AsBool() == (state == WatchStation.SeaState.DeadCalm),
                "The watch room coffee did not follow the sea state.");
            foreach (Button button in hud.WeatherButtons.GetChildren())
            {
                Check(button.ButtonPressed == (button.GetIndex() == (int)state), "Weather selector lost sync.");
            }
        }
        Check(station.SetWeather((WatchStation.SeaState)(-1)) == Error.InvalidParameter, "Unknown weather must be rejected.");
    }

    private void VerifyWeatherPrograms(Survey survey)
    {
        var menu = survey.Display.GetNode<MenuButton>("%WeatherPrograms");
        var weather = survey.Station.Ocean;
        var process = weather.Processes[1];
        menu.GetPopup().EmitSignal(PopupMenu.SignalName.IdPressed, 2);
        Check(weather.CurrentProcess == process && weather.ControlMode == WeatherControlMode.Directed
            && menu.Text.Contains(process.DisplayName), "Process menu did not direct the live station.");
        menu.GetPopup().EmitSignal(PopupMenu.SignalName.IdPressed, 0);
        Check(weather.CurrentProcess != null && weather.ControlMode == WeatherControlMode.Automatic
            && menu.Text.Contains("自动"), "Process menu did not hand control back to the scheduler.");
    }

    private void VerifyDisplayReplacement(Survey survey)
    {
        var tour = survey.Tour;
        var old = survey.Display;
        var clock = survey.Station.Clock;
        var oldRate = old.GetNode<SpinBox>("%ClockRate");
        double recorded = oldRate.Value;
        tour.RemoveChild(old);
        var next = GD.Load<PackedScene>("res://survey/field_display.tscn").Instantiate<FieldDisplay>();
        clock.PreviewDaylightAt(new TimeOnly(0, 0));
        tour.AddChild(next);
        tour.AttachDisplay(next);
        Check(next.GetNode<MenuButton>("%DaylightMenu").Text.Contains("00:00"), "Replacement display lost its station's daylight preview.");
        SelectDaylight(old, "正午");
        Check(clock.Daylight.Hour == 0d, "A detached display still controls daylight.");
        clock.ClearDaylightPreview();
        var rate = next.GetNode<SpinBox>("%ClockRate");
        double changed = recorded == 3 ? 4 : 3;
        clock.SetRateMultiplier(changed);
        Check(oldRate.Value == recorded && rate.Value == changed, "A detached display still follows the station clock.");
        old.EmitSignal(FieldDisplay.SignalName.ClockRateRequested, 7.0);
        Check(clock.RateMultiplier == changed, "A detached display still controls the station clock.");
        old.Free();
        var beacon = survey.Station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        bool before = beacon.Powered;
        next.EmitSignal(FieldDisplay.SignalName.PowerRequested);
        Check(beacon.Powered != before, "The replacement HUD must issue exactly one power change.");
        survey.Station.Ocean.SetRainOverride(17);
        Check(next.GetNode<SpinBox>("%RainRate").Value == 17, "Replacement weather readout is stale.");
        clock.SetRateMultiplier(recorded);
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

    private async Task VerifyWalkEditor(Survey survey)
    {
        var walker = survey.Rig.Walker;
        var position = walker.GlobalPosition;
        survey.Display.ToggleConditions();
        Input.ActionPress("survey_forward");
        Input.ActionPress("survey_rise");
        for (int tick = 0; tick < 8; tick++)
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        Input.ActionRelease("survey_rise");
        Input.ActionRelease("survey_forward");
        survey.Display.CloseEditor();
        Check(walker.IsOnFloor() && walker.GlobalPosition.DistanceTo(position) < 0.05f,
            "Editing the survey let a move or jump reach the grounded walker.");
    }

    private async Task VerifyDivingEditor(Survey survey)
    {
        var rig = survey.Rig;
        rig.SetPhysicsProcess(true);
        var openWater = new Vector2(0, 100);
        var eye = new Vector3(openWater.X, survey.Station.SeaHeightAt(openWater) - 3, openWater.Y);
        rig.Walker.PlaceEye(eye);
        survey.Display.ToggleConditions();
        foreach (var action in new[] { "survey_rise", "survey_descend" })
        {
            Input.ActionPress(action);
            for (int tick = 0; tick < 8; tick++)
                await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
            Input.ActionRelease(action);
            Check(rig.Walker.EyePosition().DistanceTo(eye) < 0.05f,
                $"Editing the survey let {action} reach the submerged walker.");
        }
        survey.Display.CloseEditor();
    }

    private async Task VerifyDoorway(Survey survey)
    {
        SurveyCamera rig = survey.Rig;
        TowerShelter shelter = survey.GetNode<TowerShelter>("WatchStation/LighthouseSite/Shelter");
        Input.ActionPress("survey_forward");
        for (int step = 0; step < 90; step++)
        {
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        }
        Input.ActionRelease("survey_forward");
        Check(shelter.Encloses(rig.Camera.GlobalPosition), "A walker must be able to enter through the south door.");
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
            Check(InputMap.ActionGetEvents(action).Count != 0, "Missing survey binding for " + action);
        }
    }

    private async Task VerifySpiralStair(Survey survey)
    {
        SurveyCamera rig = survey.Rig;
        Node3D quarters = survey.GetNode<Node3D>("WatchStation/LighthouseSite/Quarters");
        Node3D landing = quarters.GetNode<Node3D>("LanternControls");
        var body = rig.Walker;
        rig.SetPhysicsProcess(false);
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
