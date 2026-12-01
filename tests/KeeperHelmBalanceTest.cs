using Godot;
using System;
using System.Threading.Tasks;

public partial class KeeperHelmBalanceTest : AsyncSceneTest
{
    private const string BoatScene = "res://game/voyage/boat/survey_boat.tscn";
    private const string PlayerScene = "res://game/player.tscn";
    private const float TestHeading = .84f;
    private const float WaveAcceleration = 9f, TurnAcceleration = 5.8f, ThrottleAcceleration = 4.6f;
    private const float TurnRate = .72f;
    private const int LoadingTicks = 34, SettlingTicks = 68;
    private const float WheelDriftMeters = .004f, ThrottleDriftMeters = .008f, BootDriftMeters = .001f;
    private const float ResetDropTolerance = .001f, RestRollToleranceDegrees = .08f;

    private SurveyBoat _boat;
    private PatrolPlayer _player;
    private Skeleton3D _rig;
    private int _pelvis, _chest, _leftBoot, _rightBoot, _leftWrist, _rightWrist;
    private Pose _rest, _current;
    private float _wheelDrift, _throttleDrift, _bootDrift;
    private int _samples;

    private readonly record struct Pose(float SeatHeight, Vector3 ChestDegrees, Vector3 LeftBoot, Vector3 RightBoot);

    protected override async Task RunTest()
    {
        CreateHelm();
        _rig.SkeletonUpdated += ReadPose;
        try
        {
            await Ticks(SettlingTicks);
            _rest = _current;
            _rig.SkeletonUpdated += CheckContacts;
            await CheckWave();
            await CheckTurn();
            await CheckThrottle();
            await CheckPlacement();
            ReportContacts();
        }
        finally
        {
            _rig.SkeletonUpdated -= ReadPose;
            _rig.SkeletonUpdated -= CheckContacts;
            _boat.QueueFree();
        }
        Quit();
    }

    private void CreateHelm()
    {
        _boat = GD.Load<PackedScene>(BoatScene).Instantiate<SurveyBoat>();
        _boat.GravityScale = _boat.LinearDamp = _boat.AngularDamp = 0f;
        Root.AddChild(_boat);
        PlaceHull(Vector3.Zero);
        _player = GD.Load<PackedScene>(PlayerScene).Instantiate<PatrolPlayer>();
        Root.AddChild(_player);
        _player.TakeHelm(_boat.Seat, TestHeading, 0);
        _rig = _player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        _pelvis = KeeperBody.RequireBone(_rig, "Pelvis");
        _chest = KeeperBody.RequireBone(_rig, "Chest");
        _leftBoot = KeeperBody.RequireBone(_rig, "BootL");
        _rightBoot = KeeperBody.RequireBone(_rig, "BootR");
        _leftWrist = KeeperBody.RequireBone(_rig, "HandL");
        _rightWrist = KeeperBody.RequireBone(_rig, "HandR");
    }

    private void PlaceHull(Vector3 velocity)
    {
        var pose = new Transform3D(new Basis(Vector3.Up, TestHeading), _boat.GlobalPosition);
        _boat.PlaceHull(pose, velocity, Vector3.Zero, BoatMooring.Free, Vector2.Zero, 0);
    }

    private async Task CheckWave()
    {
        await DriveWithAcceleration(Vector3.Up * WaveAcceleration);
        float drop = _rest.SeatHeight - _current.SeatHeight;
        Require(drop is > .008f and < .017f, $"Upward swell compression {drop * 1000:F1} mm.");
        await Ticks(SettlingTicks);
        Require(Mathf.Abs(_rest.SeatHeight - _current.SeatHeight) < ResetDropTolerance, "The seat did not recover after the swell.");
        GD.Print($"Helm swell compression {drop * 1000:F1} mm.");
    }

    private async Task CheckTurn()
    {
        _boat.AngularVelocity = Vector3.Up * TurnRate;
        await DriveWithAcceleration(Vector3.Right * TurnAcceleration);
        float roll = _current.ChestDegrees.Z;
        Require(roll is > 2f and < 4.1f, $"Starboard turn roll {roll:F2} degrees.");
        _boat.AngularVelocity = Vector3.Up * -TurnRate;
        await DriveWithAcceleration(Vector3.Left * TurnAcceleration);
        float opposite = _current.ChestDegrees.Z;
        Require(opposite is < -2f and > -4.1f, $"Port turn roll {opposite:F2} degrees.");
        _boat.AngularVelocity = Vector3.Zero;
        await Ticks(SettlingTicks);
        Require(Mathf.Abs(_current.ChestDegrees.Z) < RestRollToleranceDegrees, "The chest did not center after turning.");
        GD.Print($"Helm turn roll {roll:F2} and {opposite:F2} degrees.");
    }

    private async Task CheckThrottle()
    {
        float start = _current.ChestDegrees.X;
        await DriveWithAcceleration(Vector3.Forward * ThrottleAcceleration);
        float acceleration = _current.ChestDegrees.X - start;
        await Ticks(SettlingTicks);
        start = _current.ChestDegrees.X;
        await DriveWithAcceleration(Vector3.Back * ThrottleAcceleration);
        float braking = _current.ChestDegrees.X - start;
        Require(acceleration > 1.5f && braking < -1.5f,
            $"Expected opposing chest pitch, saw {acceleration:F2} and {braking:F2} degrees.");
        GD.Print($"Helm acceleration and brake pitch {acceleration:F2} and {braking:F2} degrees.");
    }

    private async Task CheckPlacement()
    {
        const float RelocatedSpeed = 11f;
        await DriveWithAcceleration(Vector3.Up * WaveAcceleration);
        Require(_rest.SeatHeight - _current.SeatHeight > .008f, "The helm must be loaded before relocation.");
        PlaceHull(_boat.GlobalBasis.Z * RelocatedSpeed);
        await ToSignal(_rig, Skeleton3D.SignalName.SkeletonUpdated);
        float initial = Mathf.Abs(_rest.SeatHeight - _current.SeatHeight);
        Require(initial < ResetDropTolerance, $"Relocation inherited {initial * 1000:F1} mm of seat compression.");
        await Ticks(LoadingTicks);
        float settled = Mathf.Abs(_rest.SeatHeight - _current.SeatHeight);
        Require(settled < ResetDropTolerance && Mathf.Abs(_current.ChestDegrees.Z) < RestRollToleranceDegrees,
            "Relocation at a new speed applied a false weight shift.");
        GD.Print($"Helm relocation seat deviation {initial * 1000:F1} mm on the first pose and {settled * 1000:F1} mm in motion.");
    }

    private async Task DriveWithAcceleration(Vector3 localAcceleration)
    {
        for (int i = 0; i < LoadingTicks; i++)
        {
            _boat.LinearVelocity += _boat.GlobalBasis * localAcceleration / Engine.PhysicsTicksPerSecond;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private void ReadPose()
    {
        var angles = _rig.GetBonePoseRotation(_chest).GetEuler() * (180f / Mathf.Pi);
        _current = new(_rig.GetBonePosePosition(_pelvis).Y, angles, _rig.GetBoneGlobalPose(_leftBoot).Origin,
            _rig.GetBoneGlobalPose(_rightBoot).Origin);
    }

    private void CheckContacts()
    {
        _wheelDrift = Mathf.Max(_wheelDrift, PalmError(KeeperHand.Left, _leftWrist));
        _throttleDrift = Mathf.Max(_throttleDrift, PalmError(KeeperHand.Right, _rightWrist));
        _bootDrift = Mathf.Max(_bootDrift,
            Mathf.Max(_rest.LeftBoot.DistanceTo(_current.LeftBoot), _rest.RightBoot.DistanceTo(_current.RightBoot)));
        _samples++;
    }

    private float PalmError(KeeperHand hand, int wrist)
    {
        var palm = _rig.GetGlobalTransformInterpolated() * (_rig.GetBoneGlobalPose(wrist) * KeeperArmSolver.SocketOffset(hand));
        return palm.DistanceTo(_boat.HelmContact(hand).WorldPalm.Origin);
    }

    private void ReportContacts()
    {
        var report = $"Helm contacts over {_samples} poses, wheel {_wheelDrift * 1000:F2} mm, " +
            $"throttle {_throttleDrift * 1000:F2} mm, boot {_bootDrift * 1000:F2} mm.";
        Require(_samples > LoadingTicks && _wheelDrift < WheelDriftMeters && _throttleDrift < ThrottleDriftMeters &&
            _bootDrift < BootDriftMeters, report);
        GD.Print(report);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
