using Godot;
using System;
using System.Threading.Tasks;

public partial class PatrolLocomotionTest : AsyncSceneTest
{
    private const string Forward = "survey_forward", Right = "survey_right", Fast = "survey_fast";
    private const string Crouch = "patrol_crouch", Climb = "patrol_climb";
    private const string StickForward = "patrol_pad_forward", StickSprint = "patrol_pad_sprint";
    private const string LookDown = "patrol_look_down", LookRight = "patrol_look_right", Back = "survey_back";
    private const float LowStep = 0.25f, HighWall = 0.80f, BeamClearance = 1.48f;
    private const float HeightTolerance = 0.035f, SpeedTolerance = 0.08f;
    private const float ForwardLane = 0, StepLane = 5, WallLane = 10, BeamLane = -5, LadderLane = -10;
    private const float LandingHeight = 2.4f, NearFace = -1f;
    private const float MinimumBobTravel = 0.001f, MinimumFovChange = 0.1f;
    private static readonly float RollTolerance = Mathf.DegToRad(0.05f);
    private PackedScene _playerScene;
    private PatrolPlayer _player;
    private Marker3D _spawn;
    private Node3D _arena;
    private float _restFov;

    protected override async Task RunTest()
    {
        _arena = new Node3D();
        Root.AddChild(_arena);
        BuildTerrain();
        _spawn = new Marker3D();
        _arena.AddChild(_spawn);
        _playerScene = GD.Load<PackedScene>("res://game/player.tscn");
        _player = AddPlayer();
        _restFov = _player.Lens.Fov;
        await CheckWalkAndSprint();
        await CheckSprintStop();
        await CheckTurnAndReverse();
        await CheckStrafeAndBrake();
        await CheckPadSprint();
        await CheckSteps();
        await CheckCrouch();
        await CheckClimb();
        await CheckDescend();
        await CheckSwimming();
        _player.SetControlled(false);
        GD.Print("Patrol locomotion checks passed.");
        Quit();
    }

    private void BuildTerrain()
    {
        AddBlock(new Vector3(0, -0.5f, 0), new Vector3(50, 1, 60));
        AddStep(StepLane, LowStep);
        AddStep(WallLane, HighWall);
        const float beamThickness = 0.2f;
        AddBlock(new Vector3(BeamLane, BeamClearance + beamThickness / 2, 0), new Vector3(3, beamThickness, 2));
        var ladder = new PatrolLadder { Position = Vector3.Right * LadderLane, Height = LandingHeight };
        _arena.AddChild(ladder);
        const float deckDepth = 3f, deckThickness = 0.2f, deckFront = -0.40f;
        AddBlock(new Vector3(LadderLane, LandingHeight - deckThickness / 2, deckFront - deckDepth / 2),
            new Vector3(2, deckThickness, deckDepth));
    }

    private void AddStep(float lane, float height)
    {
        const float depth = 4f;
        AddBlock(new Vector3(lane, height / 2, NearFace - depth / 2), new Vector3(2, height, depth));
    }

    private void AddBlock(Vector3 center, Vector3 size)
    {
        var block = new StaticBody3D { Position = center };
        block.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        _arena.AddChild(block);
    }

    private PatrolPlayer AddPlayer()
    {
        var instance = _playerScene.Instantiate<PatrolPlayer>();
        _arena.AddChild(instance);
        return instance;
    }

    private async Task Place(float lane, float z = 0f)
    {
        _spawn.Position = new Vector3(lane, HeightTolerance, z);
        _player.SpawnAt(_spawn);
        _player.SetControlled(true);
        await Seconds(0.35f);
        Require(_player.IsOnFloor(), "Patrol capsule did not settle on the fixture floor.");
    }

    private async Task CheckWalkAndSprint()
    {
        await Place(ForwardLane);
        Input.ActionPress(Forward);
        await Seconds(0.8f);
        RequirePace(_player.WalkingSpeed, "Forward walk");
        float highest = float.MinValue, lowest = float.MaxValue;
        for (int tick = 0; tick < Engine.PhysicsTicksPerSecond; tick++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            float eye = _player.Lens.GlobalPosition.Y - _player.GlobalPosition.Y;
            highest = Mathf.Max(highest, eye);
            lowest = Mathf.Min(lowest, eye);
        }
        Require(highest - lowest > MinimumBobTravel, $"No walking head motion: {highest - lowest:F4} m.");
        Input.ActionPress(Fast);
        await Seconds(0.8f);
        RequirePace(_player.FastWalkingSpeed, "Forward sprint");
        Require(_player.Lens.Fov > _restFov + MinimumFovChange, $"Sprint left FOV at {_player.Lens.Fov:F3}.");
        Input.ActionPress(Right);
        await Seconds(0.65f);
        RequirePace(_player.FastWalkingSpeed, "Forward diagonal sprint");
        Input.ActionRelease(Forward);
        Input.ActionRelease(Right);
        Input.ActionRelease(Fast);
    }

    private async Task CheckSprintStop()
    {
        await Place(ForwardLane);
        float firstPlant = float.NaN, launchZ = _player.Position.Z;
        void Plant(AudibleStride _)
        {
            if (float.IsNaN(firstPlant)) firstPlant = launchZ - _player.Position.Z;
        }
        _player.StrideTaken += Plant;
        Input.ActionPress(Forward);
        Input.ActionPress(Fast);
        try { await Seconds(0.8f); }
        finally { _player.StrideTaken -= Plant; }
        Require(firstPlant is > 0 and < .31f, $"Sprint launch delayed its first plant until {firstPlant:F3} m.");
        float startingSpeed = _player.Velocity.Slide(Vector3.Up).Length();
        RequirePace(_player.FastWalkingSpeed, "Sprint before braking");
        Vector3 releasedAt = _player.Position;
        Input.ActionRelease(Forward);
        await Until(() => _player.Velocity.Slide(Vector3.Up).Length() < PlayerPatrol.MaxStoppedSpeed,
            PlayerPatrol.FloorSettleTime, "Releasing forward while sprinting did not stop the player.");
        Input.ActionRelease(Fast);
        float distance = releasedAt.Z - _player.Position.Z;
        float fullSpeedTick = startingSpeed / Engine.PhysicsTicksPerSecond;
        GD.Print($"Sprint release: {distance:F3} m stopping distance from {startingSpeed:F2} m/s at {Engine.PhysicsTicksPerSecond} Hz.");
        Require(distance > fullSpeedTick && distance < PlayerPatrol.MaxBrakingDistance,
            $"Sprint braking covered {distance:F3} m; expected a short, non-instant stop.");
    }

    private async Task CheckSwimming()
    {
        _player.ConfigureWater(_ => 0);
        _player.PlaceVoyager(new(80, -SurveyWalker.WaterlineAtChest, 0), 0, 0, Vector3.Zero);
        Input.ActionPress(Forward);
        try
        {
            await Seconds(1.3f);
            Require(_player.CurrentMedium == SurveyWalker.Medium.Surface, "The fixture must be in open water.");
            RequirePace(SurveyWalker.SwimSpeed, "Normal surface swim");
            int regularCycle = await MeasureBreaststroke();
            Input.ActionPress(Fast);
            await Seconds(1.3f);
            RequirePace(SurveyWalker.FastSwimSpeed, "Shift surface swim");
            int fastCycle = await MeasureBreaststroke();
            Require(Math.Abs(fastCycle - regularCycle) <= 2, $"Fast swim changed stroke period: {regularCycle} / {fastCycle} ticks.");
        }
        finally { Input.ActionRelease(Fast); Input.ActionRelease(Forward); }
        await CheckPadDive();
    }

    private async Task<int> MeasureBreaststroke()
    {
        var rig = _player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        var left = rig.GetNode<Node3D>("HandLAttachment/Grip");
        var right = rig.GetNode<Node3D>("HandRAttachment/Grip");
        int stage = 0, started = 0;
        bool wasForward = true;
        float maxAsymmetry = 0;
        for (int i = 0; i < 4 * Engine.PhysicsTicksPerSecond; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            var l = rig.ToLocal(left.GlobalPosition);
            var r = rig.ToLocal(right.GlobalPosition);
            maxAsymmetry = Mathf.Max(maxAsymmetry, Math.Abs(l.Z - r.Z));
            Require(l.X < 0 && r.X > 0, $"Swimming palms crossed: {l}, {r}.");
            bool forward = r.X < .16f && r.Z < -.44f;
            if (stage == 0 && forward && !wasForward) { stage++; started = i; }
            else if (stage == 1 && r.X > .35f)
            {
                CheckCatchFaces(rig, left, right);
                stage++;
            }
            else if (stage == 2 && r.Z > -.31f && r.X < .24f) stage++;
            else if (stage == 3 && forward)
            {
                GD.Print($"Breaststroke {_player.CurrentMedium}: {i-started} ticks, peak fore-aft asymmetry {maxAsymmetry * 1000:F1} mm.");
                Require(maxAsymmetry < .035f, "Swimming palms lost symmetry.");
                return i - started;
            }
            wasForward = forward;
        }
        throw new InvalidOperationException($"Breaststroke stopped at stage {stage}.");
    }

    private static void CheckCatchFaces(Skeleton3D rig, Node3D left, Node3D right)
    {
        var toRig = rig.GlobalBasis.Inverse();
        var leftPalm = toRig * left.GlobalBasis.X;
        var rightPalm = toRig * -right.GlobalBasis.Y;
        Require(leftPalm.X < -.30f && rightPalm.X > .30f && leftPalm.Z > .12f && rightPalm.Z > .12f,
            $"At the wide catch, palms should face outward and sweep water back: {leftPalm}, {rightPalm}.");
    }

    private async Task CheckPadDive()
    {
        Input.ActionPress(StickForward);
        Input.ActionPress("patrol_pad_dive");
        try
        {
            await Seconds(.4f);
            Input.ActionPress(StickSprint);
            await Seconds(.08f);
            Input.ActionRelease(StickSprint);
            await Seconds(1f);
            Require(_player.CurrentMedium == SurveyWalker.Medium.Diving, "Pad dive did not submerge the player.");
            RequirePace(SurveyWalker.FastSwimSpeed, "Stick-click fast dive");
            Require(_player.Velocity.Y < -SurveyWalker.DiveSpeed - .5f, "Fast dive did not speed up descent.");
            Input.ActionRelease(StickForward);
            await Seconds(.15f);
            Input.ActionPress(StickForward);
            await Seconds(1.2f);
            RequirePace(SurveyWalker.SwimSpeed, "Swim after centering stick");
            Input.ActionRelease("patrol_pad_dive");
            await Seconds(1f);
            await MeasureBreaststroke();
        }
        finally { Input.ActionRelease(StickForward); Input.ActionRelease(StickSprint); Input.ActionRelease("patrol_pad_dive"); }
    }

    private async Task CheckTurnAndReverse()
    {
        await Place(ForwardLane);
        Input.ActionPress(Forward);
        Input.ActionPress(Fast);
        await Seconds(0.8f);
        const float quarterTurn = 90f;
        TurnByStick(quarterTurn);
        Vector3 newHeading = -_player.Lens.GlobalBasis.Z;
        Require((-_player.Lens.GlobalBasis.Z).Dot(Vector3.Right) > 0.999f, "Look failed to respond to sharp turn.");
        await ToSignal(this, SignalName.PhysicsFrame);
        Vector3 firstVelocity = _player.Velocity;
        Require(firstVelocity.Dot(Vector3.Forward) > SpeedTolerance && firstVelocity.Dot(newHeading) > 0.001f,
            $"First turn tick lost the movement arc: {firstVelocity}.");
        await Seconds(0.55f);
        Require(_player.Velocity.Dot(newHeading) > _player.FastWalkingSpeed - SpeedTolerance,
            $"Velocity did not realign with view after short arc: {_player.Velocity}.");
        Input.ActionRelease(Forward);
        Input.ActionPress(Back);
        await Seconds(0.8f);
        RequirePace(_player.WalkingSpeed, "Reversing with Shift held");
        Require(_player.Velocity.Dot(newHeading) < -_player.WalkingSpeed + SpeedTolerance,
            $"Holding back moved in the wrong direction: {_player.Velocity}.");
        Input.ActionRelease(Back);
        Input.ActionRelease(Fast);
    }

    private void TurnByStick(float degrees)
    {
        // A single known yaw isolates the motor response from display refresh and mouse capture.
        Input.ActionPress(LookRight);
        _player._Process(degrees / _player.ViewProfile.LookDegreesPerSecond);
        Input.ActionRelease(LookRight);
    }

    private async Task CheckStrafeAndBrake()
    {
        await Place(ForwardLane);
        Input.ActionPress(Right);
        Input.ActionPress(Fast);
        await Seconds(1f);
        RequirePace(_player.WalkingSpeed, "Pure strafe with Shift");
        Require(_player.Lens.Rotation.Z < -RollTolerance, $"Right strafe roll: {_player.Lens.Rotation.Z:F4}.");
        Require(Mathf.Abs(_player.Lens.Fov - _restFov) < MinimumFovChange, "Pure strafe widened sprint FOV.");
        Input.ActionRelease(Right);
        Input.ActionRelease(Fast);
        await Seconds(1f);
        Require(Mathf.Abs(_player.Lens.Rotation.Z) < RollTolerance, "Strafe roll persisted at rest.");
    }

    private async Task CheckPadSprint()
    {
        await Place(ForwardLane);
        Input.ActionPress(StickForward);
        await Seconds(0.2f);
        Input.ActionPress(StickSprint);
        await Seconds(0.1f);
        Input.ActionRelease(StickSprint);
        await Seconds(0.8f);
        RequirePace(_player.FastWalkingSpeed, "Left-stick click released while forward");
        Input.ActionRelease(StickForward);
        await Seconds(0.4f);
        Input.ActionPress(StickForward);
        await Seconds(0.8f);
        RequirePace(_player.WalkingSpeed, "Left stick advanced after returning to neutral");
        Input.ActionRelease(StickForward);
    }

    private async Task CheckSteps()
    {
        await Place(StepLane);
        Input.ActionPress(Forward);
        await Seconds(1.25f);
        Input.ActionRelease(Forward);
        Require(_player.Position.Z < NearFace - 0.5f && Mathf.Abs(_player.Position.Y - LowStep) < HeightTolerance,
            $"Walk failed to mount {LowStep:F2} m tread: {_player.Position}.");
        await Place(WallLane);
        Input.ActionPress(Forward);
        Input.ActionPress(Fast);
        await Seconds(1.25f);
        Input.ActionRelease(Forward);
        Input.ActionRelease(Fast);
        Require(_player.Position.Z >= NearFace && Mathf.Abs(_player.Position.Y) < HeightTolerance,
            $"Forward sprint climbed {HighWall:F2} m wall: {_player.Position}.");
    }

    private async Task CheckCrouch()
    {
        await Place(BeamLane, 1.8f);
        var observer = AddPlayer();
        observer.SetControlled(false);
        observer.Position = Vector3.Right * ForwardLane;
        var capsule = CapsuleOf(_player);
        var untouched = CapsuleOf(observer);
        float standing = capsule.Height;
        Input.ActionPress(Crouch);
        await Seconds(0.45f);
        Require(capsule.Height < BeamClearance, $"Crouched height {capsule.Height:F3} exceeds low beam.");
        Require(Mathf.IsEqualApprox(untouched.Height, standing), "Crouching changed the other instance's capsule.");
        Input.ActionPress(Forward);
        await Until(() => _player.Position.Z < 0.65f, 3f, "Crouched player could not enter under the low beam.");
        Input.ActionRelease(Forward);
        Input.ActionRelease(Crouch);
        await Seconds(0.5f);
        Require(capsule.Height < BeamClearance && _player.Lens.GlobalPosition.Y < BeamClearance,
            $"Standing or camera penetrated beam: capsule {capsule.Height:F3}, eye {_player.Lens.GlobalPosition.Y:F3}.");
        Input.ActionPress(Forward);
        await Until(() => _player.Position.Z < -1.5f, 4f, "Crouched player failed to leave the beam.");
        Input.ActionRelease(Forward);
        await Seconds(0.5f);
        Require(Mathf.IsEqualApprox(capsule.Height, standing), "Releasing crouch failed to stand in open space.");
        observer.QueueFree();
    }

    private async Task CheckClimb()
    {
        await Place(LadderLane, 0.65f);
        Input.ActionPress(Climb);
        await Seconds(0.1f);
        Input.ActionRelease(Climb);
        Input.ActionPress(Forward);
        Input.ActionPress(LookDown);
        await Until(() => _player.Position.Y > LandingHeight / 2, 4f, "Forward failed to climb while looking down.");
        Require(_player.Lens.GlobalRotation.X < -0.1f, $"Look input failed while climbing: {_player.Lens.GlobalRotation.X:F3}.");
        Input.ActionRelease(LookDown);
        await Until(() => _player.Position.Z < -1f, 4f, "Holding forward failed to step off the upper landing.");
        Input.ActionRelease(Forward);
        await Seconds(0.5f);
        Require(_player.IsOnFloor() && Mathf.Abs(_player.Position.Y - LandingHeight) < HeightTolerance,
            $"Landing failed to support player after climb: {_player.Position}.");
    }

    private async Task CheckDescend()
    {
        TurnByStick(180f);
        Input.ActionPress(Climb);
        await Seconds(0.1f);
        Input.ActionRelease(Climb);
        Input.ActionPress(Back);
        await Until(() => _player.Position.Y < LandingHeight / 2, 3f, "Confirm at the top did not start descent.");
        Require(Mathf.Abs(_player.Position.Z) < HeightTolerance, $"Descent left the ladder rail: {_player.Position}.");
        await Until(() => _player.Position.Z > 0.62f, 3f, "Descending did not return the player to the lower landing.");
        Input.ActionRelease(Back);
        await Seconds(0.4f);
        Require(_player.IsOnFloor() && Mathf.Abs(_player.Position.Y) < HeightTolerance,
            $"Descending failed to restore free movement on the floor: {_player.Position}.");
    }

    private void RequirePace(float target, string action)
    {
        var speed = _player.Velocity.Slide(Vector3.Up).Length();
        Require(Mathf.Abs(speed - target) < SpeedTolerance, $"{action}: expected {target:F2}, got {speed:F2} m/s.");
    }

    private static CapsuleShape3D CapsuleOf(PatrolPlayer player) =>
        (CapsuleShape3D)player.GetNode<CollisionShape3D>("Shape").Shape;

    private async Task Until(Func<bool> reached, float timeout, string failure)
    {
        var ticks = Mathf.CeilToInt(timeout * Engine.PhysicsTicksPerSecond);
        for (int tick = 0; tick < ticks && !reached(); tick++)
            await ToSignal(this, SignalName.PhysicsFrame);
        Require(reached(), $"{failure} Position {_player.Position}.");
    }

    private async Task Seconds(float seconds)
    {
        int ticks = Mathf.CeilToInt(seconds * Engine.PhysicsTicksPerSecond);
        for (int tick = 0; tick < ticks; tick++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
