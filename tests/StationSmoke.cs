using Godot;
using System;
using System.Threading.Tasks;

public partial class StationSmoke : AsyncSceneTest
{
    public static readonly PackedScene Survey = GD.Load<PackedScene>("res://survey/island_survey.tscn");
    public const float SurfaceTolerance = 0.02f;
    public const int SampleFrames = 40;
    public const float StairWalkRadius = 2.7f;
    public const float StairLookahead = 0.12f;
    public const int MaxStairSteps = 850;
    private int _failures = 0;

    protected override async Task RunTest()
    {
        var survey = Survey.Instantiate<global::Survey>();
        Root.AddChild(survey);
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        WatchStation station = survey.GetNode<WatchStation>("WatchStation");
        VerifyDaylight(survey);
        await VerifyBuoy(station);
        await VerifyShelter(survey);
        await VerifyDoorway(survey);
        await VerifySpiralStair(survey);
        VerifyWeatherControls(survey);
        VerifyInputs();
        survey.QueueFree();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        GD.Print(string.Format("Station smoke test finished with {0} failure(s).", _failures));
        Quit(_failures > 0 ? 1 : 0);
    }

    private void VerifyDaylight(Survey survey)
    {
        WatchStation station = survey.Station;
        var clock = station.Clock;
        Check(Mathf.Abs(clock.Hour - 12.0f) < 0.01f, "Arrivals must be at solar noon.");
        var noon = clock.SunDirection();
        Check(noon.Y > 0.0f && noon.Z > 0.0f, "The noon sun must be above the southern horizon.");
        FieldDisplay hud = survey.Display;
        foreach (IslandClock.Rate rate in Enum.GetValues<IslandClock.Rate>())
        {
            hud.EmitSignal("ClockRateRequested", (int)rate);
            clock.SetHour(23.0f);
            clock._Process(IslandClock.DaySeconds / 24.0f / (float)IslandClock.RateMultipliers[(int)rate]);
            Check(Mathf.IsZeroApprox(clock.Hour), "Clock rate or midnight wrap is incorrect.");
        }
        Check(clock.SunDirection().Y < 0.0f, "The midnight sun must be below the horizon.");
        VerifyLampControls(survey);
        Check(clock.SetHour(-1.0f) == Error.InvalidParameter, "Invalid clock hours must be rejected.");
        Check(clock.SetRate((IslandClock.Rate)9) == Error.InvalidParameter, "Invalid clock speeds must be rejected.");
        hud.EmitSignal("ClockRateRequested", (int)IslandClock.Rate.Standard);
        clock.SetHour(12.0f);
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

    private async Task VerifyShelter(Survey survey)
    {
        SurveyCamera rig = survey.GetNode<SurveyCamera>("SurveyCamera");
        WatchStation station = survey.GetNode<WatchStation>("WatchStation");
        foreach (ObservationPoint point in survey.GetNode<Node3D>("Viewpoints").GetChildren())
        {
            rig.Frame(point);
            Check(rig.Camera.GlobalPosition.IsEqualApprox(point.EyePosition()), "Invalid camera mount for " + point.Title);
            Check(station.Shelter.Encloses(point.EyePosition()) == point.Enclosed, "Unexpected shelter at " + point.Title);
        }
        rig.Frame(survey.GetNode<ObservationPoint>("Viewpoints/LanternApproach"));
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
        FieldDisplay hud = survey.GetNode<FieldDisplay>("FieldDisplay");
        foreach (WatchStation.SeaState state in new Godot.Collections.Array<WatchStation.SeaState> { WatchStation.SeaState.Squall, WatchStation.SeaState.DeadCalm, WatchStation.SeaState.BlueHour })
        {
            hud.EmitSignal("WeatherRequested", (int)state);
            Check(station.Weather == state, "Weather selection did not reach the world.");
            foreach (Button button in hud.WeatherButtons.GetChildren())
            {
                Check(button.ButtonPressed == (button.GetIndex() == (int)state), "Weather selector lost sync.");
            }
        }
        Check(station.SetWeather((WatchStation.SeaState)(-1)) == Error.InvalidParameter, "Unknown weather must be rejected.");
    }

    private async Task VerifyDoorway(Survey survey)
    {
        SurveyCamera rig = survey.GetNode<SurveyCamera>("SurveyCamera");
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
        SurveyCamera rig = survey.GetNode<SurveyCamera>("SurveyCamera");
        Node3D quarters = survey.GetNode<Node3D>("WatchStation/LighthouseSite/Quarters");
        Node3D landing = quarters.GetNode<Node3D>("LanternControls");
        var body = rig.Walker;
        rig.SetPhysicsProcess(false);
        body.GlobalPosition = quarters.ToGlobal(new Vector3(StairWalkRadius, 0.12f, 0));
        body.Velocity = Vector3.Zero;
        for (int tick = 0; tick < MaxStairSteps; tick++)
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
