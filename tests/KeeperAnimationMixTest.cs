using Godot;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Move = PatrolPlayer.Movement;

public partial class KeeperAnimationMixTest : WatchStartupTest
{
    private const string Forward = "survey_forward", Sprint = "survey_fast";
    private const string Crouch = "patrol_crouch", Turn = "patrol_look_right";
    private const float SettleSeconds = .65f, MaxStoppedSpeed = .025f;
    private const float LanternLift = .12f, RadioLift = .10f;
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
            await CheckQuickLantern();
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
        }
        finally
        {
            foreach (string action in new[] { Forward, Sprint, Crouch, Turn }) Input.ActionRelease(action);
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
        Input.ActionPress(Sprint);
        var sprint = await Record(.90f, "sprint");
        CheckPace(sprint[^1], Move.Sprinting, _subject.FastWalkingSpeed);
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

    private static void CheckTransmit(Frame[] overlap, float lanternCarry, float radioCarry)
    {
        var transmitting = overlap.Where(frame => frame.Transmitting).ToArray();
        GD.Print($"Walking use: {transmitting.Length} transmitting samples, " +
            $"peak radio {overlap.Max(frame => frame.Radio.Palm.Y):F3} m (carry {radioCarry:F3} m), " +
            $"peak lantern {overlap.Max(frame => frame.Lantern.Palm.Y):F3} m (carry {lanternCarry:F3} m).");
        Require(transmitting.Length >= 5 && transmitting[0].Radio.Palm.Y > radioCarry + RadioLift,
            "PTT did not start at the raised hand during walking.");
        Require(Mathf.Abs(transmitting[^1].ButtonTravel - KeyTravel) < KeyTolerance,
            "The actual transmit key did not complete its travel.");
        Require(transmitting.All(frame => frame.Lantern.Palm.Y > lanternCarry + LanternLift),
            "Raising the radio interrupted the lantern lift.");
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

    private static void SendUse(MouseButton button, bool pressed)
    {
        using var input = new InputEventMouseButton { ButtonIndex = button, Pressed = pressed };
        string action = button == MouseButton.Left ? "keeper_use_left" : "keeper_use_right";
        Require(input.IsAction(action), $"{button} mouse is not bound to {action}.");
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private async Task CaptureOverlap()
    {
        if (!_capture) return;
        Require(RenderingServer.GetRenderingDevice() != null, "Capture requires a Forward+ graphics device.");
        Root.HdrOutputRequested = false;
        var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 2.2f, Near = .025f };
        Game.AddChild(camera);
        var subject = Player.GetGlobalTransformInterpolated();
        camera.LookAtFromPosition(subject * new Vector3(-1.65f, 1.14f, -2.58f), subject * new Vector3(0, .89f, 0));
        camera.MakeCurrent();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string directory = ProjectSettings.GlobalizePath("res://.godot/keeper-animation-mix");
        Directory.CreateDirectory(directory);
        using var image = SdrReferenceCapture.Read(Root);
        string path = Path.Combine(directory, "quay-lantern-radio.png");
        Require(image.SavePng(path) == Error.Ok, $"Cannot save {path}.");
        Player.Lens.MakeCurrent();
        camera.QueueFree();
    }
}
