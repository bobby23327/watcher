using Godot;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Move = PatrolPlayer.Movement;

public partial class KeeperAnimationMixTest : WatchStartupTest
{
    private const string Forward = "survey_forward", Sprint = "survey_fast";
    private const string Crouch = "patrol_crouch", Turn = "patrol_look_right", LookDown = "patrol_look_down";
    private const string Jump = "survey_rise";
    private const float SettleSeconds = .65f, MaxStoppedSpeed = .025f;
    private const float LanternLift = .045f, RadioLift = .043f;
    private const float KeyTravel = .0034f, KeyTolerance = .0001f;
    private const float CarryTolerance = .065f;
    private readonly bool _capture = OS.GetCmdlineUserArgs().Contains("--capture");

    protected override async Task RunTest()
    {
        await CheckGroundTransitions();
        await OpenFromStartup();
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage the quay.");
            Require(Station.Clock.SetRateMultiplier(0) == Error.Ok && Station.Clock.SetHour(15.5) == Error.Ok,
                "Cannot set the quay lighting.");
            BindRig(Player);
            await CheckQuayJumpView();
            await CheckQuickLantern();
            await CheckSprintUse();
            await CheckSimultaneousUse();
        }
        finally
        {
            UnbindRig();
            await ClosePatrol();
        }
        GD.Print("Keeper animation mixing passed on the fixture and official patrol.");
        Quit();
    }

    private async Task CheckGroundTransitions()
    {
        var floor = new StaticBody3D { Position = Vector3.Down * .5f };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(24, 1, 40) } });
        var arena = new Node3D();
        var player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        player.Position = Vector3.Up * .035f;
        arena.AddChild(floor);
        arena.AddChild(player);
        Root.AddChild(arena);
        try
        {
            player.SetControlled(true);
            BindRig(player, floorHeight: 0);
            var standing = (await Record(SettleSeconds, "standing"))[^1];
            await CheckGaits(standing);
            await CheckTurn();
            await CheckSprintView();
            await CheckAirView();
        }
        finally
        {
            foreach (string action in new[] { Forward, Sprint, Crouch, Turn, LookDown }) Input.ActionRelease(action);
            UnbindRig();
            arena.QueueFree();
            await ToSignal(arena, Node.SignalName.TreeExited);
        }
    }

    private async Task CheckGaits(Frame standing)
    {
        Input.ActionPress(Forward);
        var walk = await Record(.90f, "walk");
        CheckPace(walk[^1], Move.Walking, _subject.WalkingSpeed);
        CheckGripContinuity(walk);
        CheckCarryFraming([standing], "standing carry");
        CheckCarryFraming(Tail(walk), "walking carry");
        Input.ActionPress(Sprint);
        var sprint = await Record(.90f, "sprint");
        CheckPace(sprint[^1], Move.Sprinting, _subject.FastWalkingSpeed);
        CheckCarryFraming(Tail(sprint), "sprint carry");
        Input.ActionRelease(Sprint);
        Input.ActionPress(Crouch);
        var crouch = await Record(1.15f, "crouch");
        CheckPace(crouch[^1], Move.Crouching, _subject.GroundProfile.CrouchSpeed);
        Input.ActionRelease(Forward);
        Input.ActionRelease(Crouch);
        var stop = await Record(.95f, "stop");
        CheckSoles(walk, "walk");
        CheckSoles(sprint, "sprint");
        CheckSoles(crouch, "crouch");
        float lanternClearance = crouch.Min(frame => frame.LanternFloorClearance);
        Require(lanternClearance > .035f, $"The crouching lantern grazed the ground ({lanternClearance * 1000:F1} mm).");
        GD.Print($"Crouching lantern minimum clearance {lanternClearance * 1000:F1} mm.");
        CheckSoles(stop, "stop");
        Require(PeakLift(walk) > .045f && PeakLift(sprint) > PeakLift(walk) + .015f &&
            PeakLift(Tail(crouch)) < PeakLift(sprint) - .030f, "Boot lift did not change with gait.");
        Require(crouch[^1].Pelvis < standing.Pelvis - .12f && crouch[^1].Head < standing.Head - .24f,
            "The crouched skeleton stayed upright.");
        Require(stop[^1].Speed < MaxStoppedSpeed && stop[^1].Movement == Move.Standing &&
            BothPlanted(stop[^1]), "The stop did not settle both soles.");
    }

    private async Task CheckTurn()
    {
        var standing = (await Record(.20f, "before turn"))[^1];
        Input.ActionPress(Turn);
        var turning = await Record(.50f, "view turn");
        Input.ActionRelease(Turn);
        var settled = await Record(.78f, "after turn");
        CheckSoles(turning.Concat(settled).ToArray(), "view turn");
        var end = settled[^1];
        Require(standing.View.Dot(end.View) < .60f && end.Root.DistanceTo(standing.Root) < .03f,
            "View input did not turn the stopped player in place.");
        Require(PeakLift(turning.Concat(settled)) > .02f && BothPlanted(end),
            "The turn did not step and settle the boots.");
        float facingLimit = Mathf.Cos(Mathf.DegToRad(30));
        Require(end.LeftBoot.Forward.Dot(end.View) > facingLimit && end.RightBoot.Forward.Dot(end.View) > facingLimit,
            "The settled boots did not follow the new heading.");
    }

    private async Task CheckSprintView()
    {
        _subject.PlaceVoyager(new(0, .035f, 8), 0, 0, Vector3.Zero);
        await Record(SettleSeconds, "before sprint view");
        Input.ActionPress(Forward);
        Input.ActionPress(Sprint);
        Input.ActionPress(LookDown);
        await Record(.72f, "sprint look down");
        // Sample collar clearance after PatrolPlayer and KeeperBody finish presenting the current frame's lens and rig.
        var downView = await RecordView(.36f, "sprint at maximum down pitch");
        var down = _frames.ToArray();
        Input.ActionPress(Turn);
        var turningView = await RecordView(.62f, "sprint turn while looking down");
        var turning = _frames.ToArray();
        foreach (string action in new[] { Forward, Sprint, LookDown, Turn }) Input.ActionRelease(action);
        CheckPace(down[^1], Move.Sprinting, _subject.FastWalkingSpeed);
        var samples = down.Concat(turning).ToArray();
        var viewSamples = downView.Concat(turningView).ToArray();
        float lowestPitch = Mathf.RadToDeg(viewSamples.Min(frame => frame.Pitch));
        float headExtent = samples.Max(frame => NeckExtent(frame.HeadAngles));
        int visibleRim = viewSamples.Max(frame => frame.VisibleCollarPoints);
        GD.Print($"Sprint view: lowest pitch {lowestPitch:F1}°, maximum neck extent {headExtent:F3}, {visibleRim} collar rim points in view.");
        Require(lowestPitch is < -65f and > -68f && headExtent <= 1.001f,
            "Running gaze did not reach its downward limit or over-rotated the neck.");
        Require(visibleRim == 0, "Looking down at speed revealed the inside of the collar.");
        Require(down[0].View.Dot(turning[^1].View) < .60f, "The neck limit prevented turning the view and body.");
    }

    private async Task CheckAirView()
    {
        _subject.PlaceVoyager(new(0, .035f, 8), 0, -PatrolPlayer.PitchLimit, Vector3.Zero);
        await Record(SettleSeconds, "before jump view");
        Input.ActionPress(Forward);
        ViewFrame[] jump;
        try { jump = await RecordJumpView(); }
        finally { Input.ActionRelease(Forward); }
        _subject.ApplyCameraComfort(new(CameraComfort.MaxVerticalFov, ReducedMotion: true));
        _subject.PlaceVoyager(new(0, 2.8f, 8), 0, -PatrolPlayer.PitchLimit, Vector3.Zero);
        var fall = await RecordView(1.35f, "wide steady view during fall and landing");
        int jumpRim = AirViewCollar(jump, "jump and turn");
        int fallRim = AirViewCollar(fall, "fall with wide steady view");
        Require(jumpRim == 0 && fallRim == 0, "Jumping or falling revealed the inside of the collar.");
    }

    private async Task<ViewFrame[]> RecordJumpView()
    {
        await Record(.36f, "walking before jump");
        await Tap(Jump);
        Input.ActionPress(Turn);
        try { return await RecordView(1.15f, "jump, turn and land"); }
        finally { Input.ActionRelease(Turn); }
    }

    private async Task CheckQuayJumpView()
    {
        await StartQuayWalk();
        Input.ActionPress(LookDown);
        ViewFrame[] jump;
        try { jump = await RecordJumpView(); }
        finally
        {
            Input.ActionRelease(Forward);
            Input.ActionRelease(LookDown);
        }
        Require(AirViewCollar(jump, "official quay jump and turn") == 0, "The official quay jump revealed the collar.");
    }

    private static int AirViewCollar(ViewFrame[] frames, string phase)
    {
        var airborne = frames.Where(frame => frame.Movement == Move.Airborne).ToArray();
        Require(airborne.Length >= 15 && frames[^1].Grounded, $"{phase} did not complete an airborne cycle.");
        int rim = frames.Max(frame => frame.VisibleCollarPoints);
        float deepest = Mathf.RadToDeg(airborne.Min(frame => frame.Pitch));
        int lastAir = System.Array.FindLastIndex(frames, frame => frame.Movement == Move.Airborne);
        int peak = System.Array.FindIndex(frames, frame => frame.VisibleCollarPoints == rim);
        GD.Print($"{phase}: {airborne.Length} airborne samples, deepest pitch {deepest:F1}°, {rim} collar points in view " +
            $"at sample {peak} (last airborne sample {lastAir}, pitch {Mathf.RadToDeg(frames[peak].Pitch):F1}°, " +
            $"air max {airborne.Max(frame => frame.VisibleCollarPoints)}, settled {frames[^1].VisibleCollarPoints}).");
        return rim;
    }

    private async Task StartQuayWalk()
    {
        var berth = Game.Voyage.Chart.HomeBerth;
        Player.PlaceVoyager(berth.LandingFeet, 0, 0, Vector3.Zero);
        var idle = await Record(SettleSeconds, "quay idle");
        Require(idle[^1].Grounded && Game.Voyage.AllowsHandInput, "The patrol is not ready for hand input at the quay.");
        Input.ActionPress(Forward);
    }

    private async Task CheckQuickLantern()
    {
        await StartQuayWalk();
        try
        {
            var walking = await Record(.64f, "walking carry");
            float carry = LanternCarry(walking);
            await CapturePatrolView("quay-carry.png");
            bool lit = _lantern.Lit;
            SendUse(MouseButton.Right, true);
            try { await Record(.05f, "lantern tap"); }
            finally { SendUse(MouseButton.Right, false); }
            CheckFlame(!lit);
            var raised = await Record(.42f, "released lantern lift");
            var lowered = await Record(.78f, "lantern lowering");
            CheckMoving(raised.Concat(lowered), "lantern tap");
            CheckGripContinuity(raised.Concat(lowered));
            GD.Print($"Lantern tap: carry {carry:F3} m, lift {raised.Max(frame => frame.Lantern.Palm.Y):F3} m, " +
                $"recovered carry {LanternCarry(lowered):F3} m.");
            Require(raised.Count(frame => frame.Lantern.Palm.Y > carry + LanternLift) >= 5,
                "The released lantern did not remain visibly raised after a tap.");
            Require(Mathf.Abs(LanternCarry(lowered) - carry) < CarryTolerance, "The lantern did not return to walking carry.");
            CheckFlame(!lit);
        }
        finally { Input.ActionRelease(Forward); }
    }

    private async Task CheckSimultaneousUse()
    {
        await StartQuayWalk();
        try
        {
            var walking = await Record(.64f, "walking before both inputs");
            float lanternCarry = LanternCarry(walking);
            float radioCarry = Tail(walking).Average(frame => frame.Radio.Palm.Y);
            bool lit = _lantern.Lit;
            SendUse(MouseButton.Right, true);
            try
            {
                CheckFlame(!lit);
                await CheckWalkingTransmit(lanternCarry, radioCarry);
                var released = await Record(.22f, "lantern held after radio release");
                Require(Tail(released).All(frame => frame.Lantern.Palm.Y > lanternCarry + LanternLift),
                    "Releasing the radio lowered the held lantern.");
                Require(released.All(frame => !frame.Transmitting && frame.ButtonTravel < KeyTolerance),
                    "The radio keyed again during release.");
                CheckMoving(released, "radio release");
                CheckFlame(!lit);
            }
            finally { SendUse(MouseButton.Right, false); }
        }
        finally { Input.ActionRelease(Forward); }
    }

    private async Task CheckWalkingTransmit(float lanternCarry, float radioCarry)
    {
        SendUse(MouseButton.Left, true);
        try
        {
            var early = await Record(.23f, "radio lift");
            Require(early.All(frame => !frame.Transmitting && frame.ButtonTravel < KeyTolerance),
                "The radio keyed at walking carry before being raised.");
            var overlap = await Record(1.03f, "simultaneous lantern and radio");
            CheckTransmit(overlap, lanternCarry, radioCarry);
            CheckMoving(early.Concat(overlap), "both items in use");
            Require(PeakLift(overlap) > .045f, "Both actions erased the walking stride.");
            CheckGripContinuity(early.Concat(overlap));
            await CaptureOverlap();
        }
        finally { SendUse(MouseButton.Left, false); }
        Require(!_radio.IsUsing && _transmitKey.Position.IsEqualApprox(_transmitRest),
            "Radio release did not clear the physical PTT immediately.");
    }

    private async Task StartSprintRunway()
    {
        var island = Station.GetNode<WindowStationIsland>("BasaltIsland");
        var route = island.Layout["route"].AsVector3Array();
        int bridgeIndex = island.Layout["bridge_index"].AsInt32();
        var start = island.ToGlobal(route[bridgeIndex].Lerp(route[bridgeIndex + 1], .15f)) + Vector3.Up * .12f;
        var forward = (island.ToGlobal(route[bridgeIndex + 1]) - start).Slide(Vector3.Up);
        Player.PlaceVoyager(start, Mathf.Atan2(-forward.X, -forward.Z), 0, Vector3.Zero);
        var idle = await Record(SettleSeconds, "bridge idle");
        Require(idle[^1].Grounded && Game.Voyage.AllowsHandInput, "The patrol is not ready for hand input on the bridge.");
        Input.ActionPress(Forward);
    }

    private async Task CheckSprintUse()
    {
        // At 6.16 m/s the continuous sprint-and-release sequence exceeds the 7 m harbour quay flat; use the official WATCH bridge span.
        await StartSprintRunway();
        SendShift(true);
        bool lit = _lantern.Lit;
        try
        {
            var sprint = await Record(.58f, "sprint before both inputs");
            CheckQuaySprint(Tail(sprint));
            float carry = LanternCarry(sprint);
            SendUse(MouseButton.Right, true, shift: true);
            SendUse(MouseButton.Left, true, shift: true);
            CheckFlame(!lit);
            await CheckSprintHold(carry, Tail(sprint).Average(frame => frame.Radio.Palm.Y));
            await CheckSprintRelease(carry, !lit);
        }
        finally
        {
            SendUse(MouseButton.Left, false);
            SendUse(MouseButton.Right, false);
            SendShift(false);
            Input.ActionRelease(Forward);
        }
    }

    private async Task CheckSprintHold(float lanternCarry, float radioCarry)
    {
        var early = await Record(.23f, "radio lift in sprint");
        Require(early.All(frame => !frame.Transmitting), "The sprint press keyed the radio before it was raised.");
        var held = await Record(.90f, "both mouse buttons held in sprint");
        CheckTransmit(held, lanternCarry, radioCarry, "Sprinting");
        CheckGripContinuity(early.Concat(held));
        CheckQuaySprint(held);
        var transmitting = held.SkipWhile(frame => !frame.Transmitting).ToArray();
        Require(transmitting
            .All(frame => frame.Transmitting && frame.Lantern.Palm.Y > lanternCarry + LanternLift),
            "Held input lapsed during the sprint stride.");
        CheckFraming(transmitting, "sprint with both items held", raised: true);
        await CapturePatrolView("quay-sprint-call.png");
    }

    private async Task CheckSprintRelease(float lanternCarry, bool lit)
    {
        SendShift(false);
        Require(!Input.IsActionPressed(Sprint), "Releasing physical Shift left sprint input active.");
        var walking = await Record(.46f, "walk with both buttons still held");
        CheckMoving(Tail(walking), "release of Shift");
        Require(walking.All(frame => frame.Transmitting && frame.Lantern.Palm.Y > lanternCarry + LanternLift),
            "Letting go of Shift interrupted a held mouse button.");
        SendUse(MouseButton.Left, false);
        Require(!_radio.IsUsing && _transmitKey.Position.IsEqualApprox(_transmitRest),
            "Releasing a mouse button after Shift did not stop the radio.");
        var lampOnly = await Record(.22f, "lantern held alone after the sprint");
        Require(lampOnly.All(frame => !frame.Transmitting && frame.Lantern.Palm.Y > lanternCarry + LanternLift),
            "Releasing the left button interrupted the held right-hand action.");
        Input.ActionRelease(Forward);
        var heldAtRest = await Record(SettleSeconds, "lantern still raised after stopping");
        SendUse(MouseButton.Right, false);
        Require(!_lantern.IsUsing, "Releasing the right button did not clear the held lantern input.");
        var lowered = await Record(.74f, "lantern lowered after the sprint");
        float drop = LanternCarry(heldAtRest) - LanternCarry(lowered);
        Require(drop > LanternLift, $"Releasing the right button lowered the lantern by only {drop:F3} m.");
        GD.Print($"Both holds survived releasing Shift. The right hand lowered the lantern by {drop:F3} m after release.");
        CheckFlame(lit);
    }

    private void CheckQuaySprint(IEnumerable<Frame> frames)
    {
        var bad = frames.FirstOrDefault(frame => !(frame.Grounded && frame.Movement == Move.Sprinting &&
            frame.Speed > Player.FastWalkingSpeed * .90f));
        Require(bad == default,
            $"The held actions did not preserve the sprint on the quay (root={bad.Root}, grounded={bad.Grounded}, move={bad.Movement}, speed={bad.Speed:F2}/{Player.FastWalkingSpeed:F2}).");
    }

    private static void CheckTransmit(Frame[] overlap, float lanternCarry, float radioCarry, string gait = "Walking")
    {
        var transmitting = overlap.Where(frame => frame.Transmitting).ToArray();
        GD.Print($"{gait} use: {transmitting.Length} transmitting samples, " +
            $"peak radio {overlap.Max(frame => frame.Radio.Palm.Y):F3} m (carry {radioCarry:F3} m), " +
            $"peak lantern {overlap.Max(frame => frame.Lantern.Palm.Y):F3} m (carry {lanternCarry:F3} m).");
        Require(transmitting.Length >= 5 && transmitting[0].Radio.Palm.Y > radioCarry + RadioLift,
            $"PTT did not start at the raised hand during {gait.ToLowerInvariant()}.");
        Require(Mathf.Abs(transmitting[^1].ButtonTravel - KeyTravel) < KeyTolerance,
            "The actual transmit key did not complete its travel.");
        Require(transmitting.All(frame => frame.Lantern.Palm.Y > lanternCarry + LanternLift),
            "Raising the radio interrupted the lantern lift.");
    }

    private static void CheckCarryFraming(IEnumerable<Frame> frames, string phase)
    {
        var samples = frames.ToArray();
        Require(samples.All(frame => frame.Radio.Palm.Y > 1.30f && frame.Lantern.Palm.Y > 1.34f &&
            Mathf.Abs(frame.Radio.Palm.X) < .30f && frame.Lantern.Palm.X < .38f),
            $"{phase} lost the adjusted carry position.");
        CheckFraming(samples, phase);
    }

    private static void CheckFraming(Frame[] frames, string phase, bool raised = false)
    {
        const float LeftEdge = .37f, RightEdge = .63f;
        float radioEdge = frames.Max(frame => frame.Framing.Radio.End.X);
        float lanternEdge = frames.Min(frame => frame.Framing.Lantern.Position.X);
        float radioVisible = frames.Min(frame => VisibleFraction(frame.Framing.Radio));
        float lanternVisible = frames.Min(frame => VisibleFraction(frame.Framing.Lantern));
        GD.Print($"{phase} screen edges {radioEdge:P1} and {lanternEdge:P1}, visible bounds {radioVisible:P1} and {lanternVisible:P1}.");
        Require(radioEdge < LeftEdge && lanternEdge > RightEdge,
            $"Held tools covered the central view during {phase}.");
        Require(radioVisible > .38f && lanternVisible > (raised ? .56f : .31f),
            $"A held tool fell out of view during {phase}.");
    }

    private static float VisibleFraction(Rect2 bounds)
    {
        if (!bounds.HasArea()) return 0;
        var visible = bounds.Intersection(new(Vector2.Zero, Vector2.One)).Size;
        return visible.X * visible.Y / (bounds.Size.X * bounds.Size.Y);
    }

    private static void CheckPace(Frame frame, Move movement, float expectedSpeed) =>
        Require(frame.Movement == movement && Mathf.Abs(frame.Speed - expectedSpeed) < .10f,
            $"Expected {movement} at {expectedSpeed:F2} m/s, got {frame.Movement} at {frame.Speed:F2} m/s.");

    private void CheckMoving(IEnumerable<Frame> frames, string phase) =>
        Require(frames.All(frame => frame.Grounded && frame.Movement == Move.Walking &&
            frame.Speed > _subject.WalkingSpeed * .85f), $"Playback broke locomotion during {phase}.");

    private void CheckFlame(bool lit) =>
        Require(_lantern.Lit == lit && _wick.Visible == lit, "The lantern input did not toggle the real flame exactly once.");

    private static float LanternCarry(Frame[] frames) => Tail(frames).Average(frame => frame.Lantern.Palm.Y);

    private static IEnumerable<Frame> Tail(Frame[] frames) => frames.Skip(frames.Length / 2);

    private static void SendShift(bool pressed)
    {
        using var input = new InputEventKey
        {
            Keycode = Key.Shift, PhysicalKeycode = Key.Shift, Pressed = pressed, ShiftPressed = pressed,
        };
        Require(input.IsAction(Sprint), "Shift is not bound to sprint.");
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private static void SendUse(MouseButton button, bool pressed, bool shift = false)
    {
        using var input = new InputEventMouseButton { ButtonIndex = button, Pressed = pressed, ShiftPressed = shift };
        string action = button == MouseButton.Left ? "keeper_use_left" : "keeper_use_right";
        Require(input.IsAction(action), $"{button} mouse is not bound to {action}.");
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private async Task CaptureOverlap()
    {
        if (!_capture) return;
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 2.2f, Near = .025f };
        Game.AddChild(camera);
        var subject = Player.GetGlobalTransformInterpolated();
        camera.LookAtFromPosition(subject * new Vector3(-1.65f, 1.14f, -2.58f), subject * new Vector3(0, .89f, 0));
        camera.MakeCurrent();
        await CapturePatrolView("quay-lantern-radio.png");
        Player.Lens.MakeCurrent();
        camera.QueueFree();
    }

    private async Task CapturePatrolView(string file)
    {
        if (!_capture) return;
        Require(RenderingServer.GetRenderingDevice() != null, "Capture requires a Forward+ graphics device.");
        Root.HdrOutputRequested = false;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string directory = ProjectSettings.GlobalizePath("res://.godot/keeper-animation-mix");
        Directory.CreateDirectory(directory);
        using var image = SdrReferenceCapture.Read(Root);
        string path = Path.Combine(directory, file);
        Require(image.SavePng(path) == Error.Ok, $"Cannot save {path}.");
    }
}
