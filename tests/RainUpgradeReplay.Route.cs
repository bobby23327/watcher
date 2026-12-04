using Godot;
using System;
using System.Threading.Tasks;
using Watcher.Domain.Weather;
using Route = RainUpgradeReplayRoute;

public partial class RainUpgradeReplay
{
    private enum Phase { Look, Yaw, Approach, Inside, DoorClosed, DoorOpening, DoorOpen, DoorClosing, Shore, Uniform, RainStopped }
    private readonly record struct Pose(Phase Phase, Vector3 Eye, Vector3 Look, Vector3 RainProbe, float? FrontMeters);

    private const string SeaBreeze = "res://world/weather/processes/sea_breeze.tres";
    private const float FarRainMeters = 800f;
    private const float DryLookFraction = 0.20f, DryYawEnd = 0.40f, CrossingEnd = 0.85f;
    private const float LookSweepDegrees = 82f;
    private const float OffshoreEyeMeters = 6.5f;
    private const float DryWindFrom = 0f, DryWindSpeed = 7f;
    private const float WatchWindFrom = 190f, WatchWindSpeed = 19f;
    private const float SquallRainMmH = 58f, WatchRainMmH = 48f;
    private const float SquallRadius = 1400f, SquallFeather = 760f;
    private const float WallWetAnchor = 580f;
    private const double StormLeaseSeconds = 3600d;
    private const int FrontSearchSteps = 17;
    private const float FrontSearchMeters = 24000f;
    private const float CellKilometresToMetres = 1000f;
    private const float SupercellEntryMeters = 1150f, WallEntryMeters = 540f, ShowerEntryMeters = 520f;
    private const float GoneRainStart = 0.56f;
    private static readonly Vector2 OffshoreAnchor = new(2750f, -2200f);
    private static readonly Vector3 ShoreEye = new(0.05f, 3.919519f, 22.3f);
    private static readonly Vector3 ShoreAim = new(-6f, 2.22f, 52f);
    private static readonly Vector3 PorchApproach = new(-3.4f, 1.65f, 10f);
    private static readonly Vector3 PorchNear = new(0.30f, 1.65f, 2.6f);
    private static readonly Vector3 DoorAim = new(0.28f, 1.24f, -0.9f);
    private Node3D _entrance;
    private PorchPressureDoor _door;
    private bool _zeroed;
    private bool IsSeaRoute => _options.Route is Route.Squall or Route.Thundershower or Route.Supercell or Route.CloudWall;

    private async Task SelectRoute()
    {
        if (IsSeaRoute)
        {
            SetOffshoreWeather();
            await ParkBoatAtLookout();
        }
        else
        {
            Require(Station.SetWeatherPreset(WeatherPreset.Squall) == Error.Ok, "Cannot stage the WATCH squall.");
            Weather.SetWindOverride(WatchWindFrom, WatchWindSpeed);
            Weather.SetRainOverride(WatchRainMmH);
            if (_options.Route is Route.WatchApproach or Route.WatchDoor) await PreparePorch();
        }
        PoseRoute(0);
        Station.GetNode<CoastalSubmersion>("Submersion").CameraRelocated(_eye);
    }

    private void SetOffshoreWeather()
    {
        var process = (WeatherProcess)GD.Load<WeatherProcess>(SeaBreeze).Duplicate(true);
        var stage = process.Stages[0];
        stage.DurationSeconds = StormLeaseSeconds;
        stage.DryBackground = true;
        stage.Air = new WeatherProfile { WindFromDegrees = DryWindFrom, WindSpeed = DryWindSpeed };
        if (_options.Route == Route.Squall) stage.Sea = WatchStation.SeaState.Squall;
        Weather.SetConditions(stage.Air.Read());
        Weather.PlayProcess(process, Seed);
        var local = OffshoreAnchor - Voyage.Origin;
        switch (_options.Route)
        {
            case Route.Squall:
                _weatherLease = Weather.AddInfluence(new(WeatherArea.Circle(local, SquallRadius, SquallFeather),
                    StormLeaseSeconds, rain: RainInfluence.AtLeast(SquallRainMmH), fadeInSeconds: 0));
                break;
            case Route.Thundershower:
                _weatherLease = Weather.SpawnStormCell(WeatherCellKind.Thundershower, local, StormLeaseSeconds, Seed, StormCellStart.Mature);
                break;
            case Route.Supercell:
                _weatherLease = Weather.SpawnStormCell(WeatherCellKind.Supercell, local, StormLeaseSeconds, Seed, StormCellStart.Mature);
                break;
            case Route.CloudWall: StageCloudWall(); break;
            default: throw new InvalidOperationException($"No sea weather for {_options.Route}.");
        }
    }

    private void StageCloudWall()
    {
        const float speed = Weather.DefaultCloudWallSpeedMetersPerSecond;
        Weather.StartCloudWall(FarRainMeters, speed, Seed);
        var local = OffshoreAnchor - Voyage.Origin;
        var sample = new Vector3(local.X, OffshoreEyeMeters, local.Y);
        var wall = Weather.CaptureCloudWall() ?? throw new InvalidOperationException("The cloud wall failed to start.");
        double age = SquallFront.FullFormationSeconds;
        // Restore a mature shelf at a surveyed wet point, including the curvature at that longitude.
        double plane = wall.InitialPlaneMeters + Weather.CloudWallDistanceAt(sample) + WallWetAnchor - age * speed;
        Weather.RestoreCloudWall(wall with { InitialPlaneMeters = plane, AgeSeconds = age });
        Require(Weather.CloudWallStrength == 1f && Weather.CloudWallDistanceAt(sample) < 0f,
            "The sea route needs a mature cloud wall at the survey transect.");
    }

    private async Task ParkBoatAtLookout()
    {
        var pose = PoseRoute(0);
        var local = Xz(pose.Eye);
        var heading = pose.Look - pose.Eye;
        float yaw = Mathf.Atan2(-heading.X, -heading.Z);
        var boat = Voyage.Boat;
        boat.Tie(new(local.X, Station.SeaHeightAt(local), local.Y), yaw);
        _game.Player.TakeHelm(boat.Seat, yaw, 0);
        _eye.MakeCurrent();
        await Draw();
    }

    private async Task PreparePorch()
    {
        Station.RequestFacility("LighthouseSite");
        await WaitFor(() => IsInstanceValid(Station.Beacon), "the authored WATCH lighthouse");
        _entrance = Station.RequireFixture("lighthouse_entrance");
        _door = Station.RequireFixture<PorchPressureDoor>("lighthouse_porch_door");
        // Script the authored panel's angle so both renders sample identical silhouettes during the sweep.
        _game.GetNode<PatrolStormInteraction>("Storm/Interaction").SetPhysicsProcess(false);
    }

    private Pose PoseRoute(float progress)
    {
        var pose = _options.Route switch
        {
            Route.WatchApproach => PorchPose(progress, movingDoor: false),
            Route.WatchDoor => PorchPose(progress, movingDoor: true),
            Route.WatchShore or Route.Zero => ShorePose(progress),
            _ => OffshorePose(progress)
        };
        _eye.LookAtFromPosition(pose.Eye, pose.Look, Vector3.Up);
        return pose;
    }

    private Pose OffshorePose(float progress)
    {
        var wet = OffshoreWetAnchor();
        var outward = _options.Route == Route.CloudWall
            ? new HorizontalWind(Weather.CloudWallFromDegrees, DryWindSpeed).Heading : Vector2.Right;
        var front = LocateRainEdge(wet, outward);
        float depth = _options.Route switch
        {
            Route.Supercell => SupercellEntryMeters, Route.CloudWall => WallEntryMeters, _ => ShowerEntryMeters
        };
        float approach = Mathf.Clamp(Mathf.InverseLerp(DryYawEnd, CrossingEnd, progress), 0f, 1f);
        float distance = Mathf.Lerp(FarRainMeters, -depth, approach);
        var eye = WaterEye(front + outward * distance);
        var phase = progress switch
        {
            < DryLookFraction => Phase.Look, < DryYawEnd => Phase.Yaw,
            < CrossingEnd => Phase.Approach, _ => Phase.Inside
        };
        var heading = -outward;
        if (phase == Phase.Yaw)
            heading = heading.Rotated(Mathf.DegToRad(LookSweepDegrees) *
                Mathf.Sin(Mathf.Tau * Mathf.InverseLerp(DryLookFraction, DryYawEnd, progress)));
        const float AimDistance = 100f, AimRise = 7f, ProbeBeyondFront = 420f;
        var aim = eye + new Vector3(heading.X * AimDistance, AimRise, heading.Y * AimDistance);
        return new(phase, eye, aim, WaterEye(Xz(eye) + heading * (Mathf.Max(distance, 0f) + ProbeBeyondFront)), distance);
    }

    private Vector2 OffshoreWetAnchor()
    {
        if (_options.Route is Route.Squall or Route.CloudWall) return OffshoreAnchor - Voyage.Origin;
        using var parameter = Weather.Atmosphere.Clouds.GetShaderParameter("storm_cell");
        var cell = parameter.AsVector4();
        Require(cell.IsFinite() && cell.Z > 0f, $"The {_options.Route} did not publish an active cell.");
        var center = new Vector2(cell.X, cell.Y) * CellKilometresToMetres;
        return _options.Route == Route.Thundershower
            ? center + Weather.Conditions.Velocity *
                ((CloudWind.ShowerBaseKm * CellKilometresToMetres - OffshoreEyeMeters) / Weather.RainFallSpeed)
            : center + SupercellForwardLobeOffset();
    }

    private Vector2 SupercellForwardLobeOffset()
    {
        using var axisValue = Weather.Atmosphere.Clouds.GetShaderParameter("cell_axis");
        using var lobeValue = Weather.Atmosphere.Clouds.GetShaderParameter("hp_forward");
        var axis = axisValue.AsVector2();
        var lobe = lobeValue.AsVector4();
        Require(axis.IsNormalized() && lobe.IsFinite() && lobe.Z > 0f && lobe.W > 0f,
            "The supercell did not publish its forward rain lobe.");
        return (axis * lobe.X + new Vector2(-axis.Y, axis.X) * lobe.Y) * CellKilometresToMetres;
    }

    private Vector2 LocateRainEdge(Vector2 wet, Vector2 outward)
    {
        Vector2 dry = wet + outward * FrontSearchMeters;
        Require(RainAtSurface(wet) > 0f && RainAtSurface(dry) == 0f,
            $"The {_options.Route} transect does not bracket a wet core and dry air (wet={RainAtSurface(wet)}, dry={RainAtSurface(dry)}).");
        for (int i = 0; i < FrontSearchSteps; i++)
        {
            var middle = wet.Lerp(dry, 0.5f);
            if (RainAtSurface(middle) > 0f) wet = middle;
            else dry = middle;
        }
        return dry;
    }

    private float RainAtSurface(Vector2 point) => Weather.RainRateAt(new Vector3(point.X, OffshoreEyeMeters, point.Y));

    private Vector3 WaterEye(Vector2 local) => new(local.X, Station.SeaHeightAt(local) + OffshoreEyeMeters, local.Y);

    private Pose ShorePose(float progress)
    {
        var phase = Phase.Shore;
        if (_options.Route == Route.Zero)
        {
            phase = progress < GoneRainStart ? Phase.Uniform : Phase.RainStopped;
            if (phase == Phase.RainStopped && !_zeroed)
            {
                Weather.SetRainOverride(0f);
                _zeroed = true;
            }
        }
        var eye = Station.ToGlobal(ShoreEye);
        var aim = Station.ToGlobal(ShoreAim);
        return new(phase, eye, aim, aim, null);
    }

    private Pose PorchPose(float progress, bool movingDoor)
    {
        var eye = _entrance.ToGlobal(movingDoor ? PorchNear : PorchApproach.Lerp(PorchNear, progress));
        var aim = _entrance.ToGlobal(DoorAim);
        const float StartOpen = 0.20f, FullyOpen = 0.48f, StartClose = 0.70f, FullyClosed = 0.95f;
        var phase = !movingDoor ? Phase.Approach : progress switch
        {
            < StartOpen => Phase.DoorClosed, < FullyOpen => Phase.DoorOpening,
            < StartClose => Phase.DoorOpen, < FullyClosed => Phase.DoorClosing, _ => Phase.DoorClosed
        };
        float opening = phase switch
        {
            Phase.DoorOpening => Mathf.InverseLerp(StartOpen, FullyOpen, progress),
            Phase.DoorOpen => 1f,
            Phase.DoorClosing => 1f - Mathf.InverseLerp(StartClose, FullyClosed, progress),
            _ => 0f
        };
        _door.Rotation = Vector3.Up * (PorchPressureDoor.OpenAngle * opening);
        return new(phase, eye, aim, aim, null);
    }
}
