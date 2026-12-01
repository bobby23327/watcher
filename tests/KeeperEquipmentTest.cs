using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperEquipmentTest : WatchStartupTest
{
    private const KeeperHand Left = KeeperHand.Left, Right = KeeperHand.Right;
    private const float GripTolerance = .0001f, ContactTolerance = .045f;
    private HandheldItem _radio, _lamp;
    private Node3D _leftSocket, _rightSocket;
    private KeeperBody _body;
    private bool _capture;
    private KeeperHands Hands => Player.Hands;
    private Vector3 Dock => Game.Voyage.Chart.HomeBerth.Land + Vector3.Up * .07f;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage a calm berth.");
            CheckArmSolve(OS.GetCmdlineUserArgs().Contains("--profile-hands"));
            _capture = OS.GetCmdlineUserArgs().Contains("--capture");
            if (_capture) ConfigureCapture();
            await Until(() => Game.Voyage.AllowsHandInput, "Voyage startup never released the patrol hand controls.");
            PlaceOnDock();
            await FindEquippedTools();
            CheckReplacement();
            await CheckSwapAndUse();
            await CheckEmptySlot();
            await CheckInterruptedSwap();
            await CheckSecondaryGrip();
            await CheckRegisteredAction();
            await Settle();
            CheckPendulum();
            await CheckHelm();
            await CheckSwimming();
            await CheckBench();
            await CheckStormHands();
            PlaceOnDock();
            if (_capture) await Capture(Dock);
            GD.Print("Keeper grip, transfer, controls, pendulum, water, helm, bench and storm checks passed.");
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private void PlaceOnDock() => Player.PlaceVoyager(Dock, Game.Voyage.Chart.HomeBerth.Yaw, 0, Vector3.Zero);

    private async Task FindEquippedTools()
    {
        _radio = Hands.GetEquipped(Left);
        _lamp = Hands.GetEquipped(Right);
        _body = Player.GetNode<KeeperBody>("Keeper");
        Require(_radio != null && _lamp != null && _radio != _lamp, "Both default tools must be equipped.");
        await Until(() => Hands.GetHeld(Left) == _radio && Hands.GetHeld(Right) == _lamp, "Initial draw failed.");
        _leftSocket = _radio.GetParent<Node3D>();
        _rightSocket = _lamp.GetParent<Node3D>();
        Require(_leftSocket != _rightSocket, "The two hands share a socket.");
        RequireBone(_radio, "HandL");
        RequireBone(_lamp, "HandR");
    }

    private static void RequireBone(HandheldItem item, params string[] bones)
    {
        for (Node node = item.GetParent(); node != null; node = node.GetParent())
            if (node is BoneAttachment3D attachment && bones.Contains(attachment.BoneName.ToString())) return;
        throw new InvalidOperationException($"{item.Name} is not attached to {string.Join(" / ", bones)}.");
    }

    private void CheckReplacement()
    {
        var spare = GD.Load<PackedScene>(_radio.SceneFilePath).Instantiate<HandheldItem>();
        try
        {
            spare.GetNode<Marker3D>("RightGrip").Free();
            try
            {
                Hands.Equip(Right, spare);
                throw new InvalidOperationException("An incompatible grip was accepted.");
            }
            catch (ArgumentException) { }
            Require(Hands.GetEquipped(Right) == _lamp && Hands.GetHeld(Right) == _lamp, "Failed fit displaced the lantern.");
            Require(Hands.Equip(Left, spare) == _radio && _radio.GetParent() == null, "Replacement lost the radio.");
            Require(Hands.Unequip(Left) == spare && spare.GetParent() == null, "Removed item is still parented.");
            Require(Hands.Equip(Left, _radio) == null, "An empty slot returned a displaced item.");
        }
        finally { spare.Free(); }
    }

    private async Task CheckSwapAndUse()
    {
        await CheckTalkPad(Left, "keeper_use_left");
        await TapSwapKey();
        await WaitHeld(_lamp, _radio);
        CheckGrip(Left, _lamp);
        CheckGrip(Right, _radio);
        await CheckTalkPad(Right, "keeper_use_right");
        await Until(() => _radio.ThumbPress < .05f, "Released PTT stayed depressed.");
        await CheckRightTrigger();
        var wick = _lamp.GetNode<Light3D>("Wick");
        bool initiallyLit = wick.Visible;
        await Tap("keeper_use_left");
        Require(wick.Visible != initiallyLit, "The left-hand use action did not switch the lantern.");
        await Tap("keeper_use_left");
        Require(wick.Visible == initiallyLit, "The lantern failed to switch back.");
        await Tap("keeper_swap");
        await WaitHeld(_radio, _lamp);
    }

    private async Task CheckTalkPad(KeeperHand hand, string action)
    {
        var actual = new BoneAttachment3D { BoneName = hand == Left ? "Pad4L" : "Pad4R" };
        _body.GetNode<Skeleton3D>("Model/Skeleton3D").AddChild(actual);
        var socket = hand == Left ? _leftSocket : _rightSocket;
        Require(_radio.TryGetUsePoint(hand, out var target), "The radio has no reachable talk button.");
        SendAction(action, true);
        try
        {
            await Until(() => _radio.ThumbPress > .98f && _radio.UsingHand == hand &&
                actual.GlobalPosition.DistanceTo(socket.ToGlobal(target)) < .009f,
                $"The {hand} thumb pad did not depress the physical PTT switch.");
            await KeeperHandCloseup.Capture(this, Player, hand, $"radio-{hand}");
        }
        finally
        {
            SendAction(action, false);
            actual.Free();
        }
    }

    private async Task TapSwapKey()
    {
        foreach (bool down in new[] { true, false })
        {
            using var key = new InputEventKey { PhysicalKeycode = Key.X, Keycode = Key.X, Pressed = down };
            Require(key.IsAction("keeper_swap"), "The physical X key is not mapped to swapping hands.");
            Input.ParseInputEvent(key);
            Input.FlushBufferedEvents();
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }

    private async Task CheckRightTrigger()
    {
        SendRightTrigger(1);
        try { await Until(() => _radio.ThumbPress > .5f, "Right trigger did not depress right-hand PTT."); }
        finally { SendRightTrigger(0); }
        await Until(() => _radio.ThumbPress < .05f, "Releasing the right trigger left PTT pressed.");
    }

    private static void SendRightTrigger(float value)
    {
        using var trigger = new InputEventJoypadMotion { Axis = JoyAxis.TriggerRight, AxisValue = value };
        Input.ParseInputEvent(trigger);
        Input.FlushBufferedEvents();
    }

    private async Task CheckEmptySlot()
    {
        Require(Hands.Unequip(Left) == _radio, "Removing the radio lost the original instance.");
        try
        {
            await Tap("keeper_swap");
            await WaitHeld(_lamp, null);
            Require(Hands.GetEquipped(Right) == null, "The empty hand kept a phantom item.");
            await Tap("keeper_swap");
            await WaitHeld(null, _lamp);
        }
        finally { Hands.Equip(Left, _radio); }
        await WaitHeld(_radio, _lamp);
    }

    private async Task CheckInterruptedSwap()
    {
        Hands.SwapHands();
        Require(Hands.GetEquipped(Left) == _lamp && Hands.GetHeld(Left) == _radio,
            "Swap did not distinguish slot ownership from physical hand contact.");
        Require(Hands.Unequip(Left) == _lamp && _lamp.GetParent() == null, "An interrupted swap lost the lamp.");
        await WaitHeld(null, _radio);
        Require(_lamp.GetParent() == null, "An old transfer reattached a removed item.");
        Hands.Equip(Left, _lamp);
        await WaitHeld(_lamp, _radio);
        Hands.SwapHands();
        await WaitHeld(_radio, _lamp);
    }

    private async Task CheckSecondaryGrip()
    {
        var tool = GD.Load<PackedScene>(_radio.SceneFilePath).Instantiate<HandheldItem>();
        var palm = _rightSocket.GlobalTransform;
        palm.Origin += Player.GlobalBasis * new Vector3(-.055f, 0, .035f);
        var support = new Marker3D { Name = "RightSupportGrip", Transform = _radio.GlobalTransform.AffineInverse() * palm };
        tool.AddChild(support);
        Require(Hands.Equip(Left, tool) == _radio, "Failed to fit the two-handed fixture.");
        Require(Hands.Unequip(Right) == _lamp, "The supporting hand did not release the lamp.");
        try
        {
            await Until(() => _body.SourceOf(Right) == KeeperHandPoseSource.Support &&
                _rightSocket.GlobalPosition.DistanceTo(support.GlobalPosition) < ContactTolerance,
                "The unoccupied hand failed to track a secondary item grip.");
            Require(Hands.GetHeld(Left) == tool && Hands.GetEquipped(Right) == null, "Support copied the item into the other slot.");
        }
        finally
        {
            Hands.Equip(Left, _radio);
            Hands.Equip(Right, _lamp);
            tool.Free();
        }
        await WaitHeld(_radio, _lamp);
    }

    private sealed class ServiceContact(Transform3D palm) : IKeeperHandAction
    {
        internal Transform3D Target = palm;
        internal bool Finished;
        internal int ReleaseCount;
        public bool TryGetContact(PatrolPlayer player, KeeperHand hand, out KeeperHandContact contact)
        {
            contact = new(Target, KeeperGrip.Pinch, .012f, .5f);
            return !Finished;
        }

        public void Released(KeeperHand hand) => ReleaseCount++;
    }

    private async Task CheckRegisteredAction()
    {
        var service = new ServiceContact(_leftSocket.GlobalTransform);
        Player.HandActions.Begin(Left, service);
        await WaitHeld(null, _lamp);
        service.Target.Origin += Player.GlobalBasis * new Vector3(.065f,-.025f,.07f);
        await Until(() => _body.SourceOf(Left) == KeeperHandPoseSource.Device &&
            _leftSocket.GlobalPosition.DistanceTo(service.Target.Origin) < ContactTolerance,
            "The registered hand action lost contact with its moving target.");
        if (KeeperHandCloseup.Enabled)
        {
            await Settle();
            await KeeperHandCloseup.Capture(this, Player, Left, "narrow-pinch-left");
        }
        service.Finished = true;
        await WaitHeld(_radio, _lamp);
        Require(service.ReleaseCount == 1, "A completed action must release its hand once.");
        Player.HandActions.Begin(Left, service);
        Player.CancelInteractions();
        Require(service.ReleaseCount == 2, "Input cancellation did not release the registered action.");
    }

    private void CheckGrip(KeeperHand side, HandheldItem item)
    {
        var error = GripError(side, item);
        Require(error < GripTolerance, $"{item.Name} lost its {side} grip by {error:F5} m.");
    }

    private float GripError(KeeperHand side, HandheldItem item)
    {
        bool left = side == Left;
        var grip = item.GetNode<Marker3D>(left ? "LeftGrip" : "RightGrip");
        var socket = left ? _leftSocket : _rightSocket;
        return grip.GlobalPosition.DistanceTo(socket.GlobalPosition);
    }

    private void CheckPendulum()
    {
        var across = SettleLamp(Vector3.Right) - SettleLamp(Vector3.Left);
        var fore = SettleLamp(Vector3.Back) - SettleLamp(Vector3.Forward);
        Require(across.Length() > .02f && fore.Length() > .02f && across.Cross(fore).Length() > .0004f,
            $"Deck accelerations did not produce two independent swing directions. Across {across}, fore {fore}.");
        SettleLamp(Vector3.Zero);
    }

    private Vector3 SettleLamp(Vector3 direction)
    {
        const float deckAcceleration = 6f, delta = 1f/120;
        for (int i = 0; i < 240; i++)
        {
            Hands.AdvanceDynamics(deckAcceleration * direction, Vector3.Zero, delta);
            CheckGrip(Right, _lamp);
        }
        return _lamp.GlobalPosition - _rightSocket.GlobalPosition;
    }

    private async Task CheckHelm()
    {
        await Tap("patrol_interact");
        await Until(() => !Player.Piloting && Player.GlobalPosition.DistanceTo(Game.Voyage.Boat.DeckExit.GlobalPosition) < .7f,
            "The first E did not board.");
        await Tap("patrol_interact");
        await FinishBoatTransfer();
        await Until(() => Player.Piloting, "E from deck did not reach the helm.");
        await WaitHeld(null, null);
        await Until(() => TouchingDevice(Left) && TouchingDevice(Right), "The helm and throttle never met both palms.");
        var deck = Game.Voyage.Boat.GetNode<Node3D>("Deck");
        var wheel = deck.GetNode<MeshInstance3D>("Launch/SteeringWheel");
        var rim = wheel.ToLocal(_leftSocket.GlobalPosition);
        Require(Mathf.Abs(new Vector2(rim.X,rim.Y).Length() - .184f) < ContactTolerance,
            $"The left palm missed the steering rim. Wheel-local palm {rim}.");
        var throttle = deck.GetNode<Marker3D>("Throttle/Travel/Grip");
        Require(throttle.GlobalPosition.DistanceTo(_rightSocket.GlobalPosition) < ContactTolerance,
            "The right palm missed the throttle lever.");
        await CaptureState("helm");
        RequireStowed(_radio);
        RequireStowed(_lamp);
        await Tap("patrol_interact");
        await FinishBoatTransfer();
        await WaitHeld(_radio, _lamp);
        Require(!Player.Piloting, "Dismount left the player at the helm.");
        PlaceOnDock();
        await Settle();
    }

    private bool TouchingDevice(KeeperHand hand)
    {
        if (!Player.TryGetDeviceHand(hand, out var contact)) return false;
        var palm = hand == Left ? _leftSocket : _rightSocket;
        return palm.GlobalPosition.DistanceTo(contact.WorldPalm.Origin) < ContactTolerance;
    }

    private void RequireStowed(HandheldItem item)
    {
        Require(item.IsVisibleInTree() && item.GetParent() != _leftSocket && item.GetParent() != _rightSocket,
            $"{item.Name} must be visible on the body when stowed.");
        RequireBone(item, "Chest", "Pelvis");
    }

    private async Task CheckSwimming()
    {
        await Tap("keeper_stow_left");
        await WaitHeld(null, _lamp);
        RequireStowed(_radio);
        var channel = Station.Coast.Island.Get("Layout").AsGodotDictionary()["boat_route"].AsVector3Array();
        var water = Station.Coast.Island.ToGlobal(channel[1]);
        water.Y = Station.SeaHeightAt(new(water.X,water.Z)) - SurveyWalker.WaterlineAtChest - .12f;
        Player.PlaceVoyager(water, 0, 0, Vector3.Zero);
        await Until(() => Player.CurrentMedium == SurveyWalker.Medium.Surface, "The route did not enter surface swimming.");
        await WaitHeld(null, null);
        RequireStowed(_lamp);
        await CheckDiveAndSurface();
        PlaceOnDock();
        await WaitHeld(null, _lamp);
        RequireStowed(_radio);
        await Tap("keeper_stow_left");
        await WaitHeld(_radio, _lamp);
        await Tap("keeper_stow_right");
        await WaitHeld(_radio, null);
        RequireStowed(_lamp);
        await Tap("keeper_stow_right");
        await WaitHeld(_radio, _lamp);
    }

    private bool BothHandsSwimming() => _body.SourceOf(Left) == KeeperHandPoseSource.Swim &&
        _body.SourceOf(Right) == KeeperHandPoseSource.Swim;

    private async Task CheckDiveAndSurface()
    {
        await Until(BothHandsSwimming, "Surface stroke did not take over both arms.");
        await CaptureState("surface");
        if (_capture || KeeperHandCloseup.Enabled) await CaptureSwimStroke("surface-stroke");
        Input.ActionPress("survey_descend");
        try { await Until(() => Player.CurrentMedium == SurveyWalker.Medium.Diving && Player.WaterDepth > SurveyWalker.EyeHeight + 1.2f,
            "Descending never reached diving depth."); }
        finally { Input.ActionRelease("survey_descend"); }
        Require(BothHandsSwimming(), "Diving interrupted the swim stroke.");
        await CaptureState("dive");
        if (_capture || KeeperHandCloseup.Enabled) await CaptureSwimStroke("dive-stroke");
        Input.ActionPress("survey_rise");
        try { await Until(() => Player.CurrentMedium == SurveyWalker.Medium.Surface, "The swimmer did not surface."); }
        finally { Input.ActionRelease("survey_rise"); }
    }

    private async Task CaptureSwimStroke(string name)
    {
        Input.ActionPress("survey_forward");
        try
        {
            // Let the tread blend into a travelling stroke, then record a full glide and recovery.
            for (int tick = 0; tick < 45; tick++) await ToSignal(this, SignalName.PhysicsFrame);
            for (int i = 0; i < 32; i++)
            {
                for (int tick = 0; tick < 3; tick++) await ToSignal(this, SignalName.PhysicsFrame);
                await CaptureState($"{name}-{i:D2}");
                if (KeeperHandCloseup.Enabled && i is 3 or 8 or 13 or 18)
                {
                    await KeeperHandCloseup.Capture(this, Player, Left, $"{name}-{i:D2}-left");
                    await KeeperHandCloseup.Capture(this, Player, Right, $"{name}-{i:D2}-right");
                }
            }
        }
        finally { Input.ActionRelease("survey_forward"); }
    }

    private async Task CheckBench()
    {
        var bench = Station.FindChildren("Checkout","Marker3D",true,false).OfType<FacilityBench>()
            .Single(node => node.Test == FacilityBench.Equipment.Diesel);
        var stance = bench.GetParent().GetParent().GetParent().GetNode<Node3D>("Operator");
        Player.PlaceVoyager(stance.GlobalPosition, stance.GlobalRotation.Y, 0, Vector3.Zero);
        await AimAt(bench.GlobalPosition);
        await Settle();
        SendAction("voyage_beacon", true);
        try
        {
            await Until(() => TouchingDevice(Left) || TouchingDevice(Right), "The working palm never reached the diesel control.");
            bool left = TouchingDevice(Left);
            var palm = left ? _leftSocket : _rightSocket;
            var grip = bench.GetNode<Marker3D>("Control/Travel/Grip");
            Require(grip.GlobalPosition.DistanceTo(palm.GlobalPosition) < ContactTolerance, "The glove missed the diesel handle.");
            var other = left ? Right : Left;
            Require(Hands.GetHeld(other) == Hands.GetEquipped(other), "The diesel control took both hands.");
            await CaptureState("workbench");
        }
        finally { SendAction("voyage_beacon", false); }
        await WaitHeld(_radio, _lamp);
    }

    private async Task CheckStormHands()
    {
        var offshore = new Vector3(240,40,0);
        var stage = new Node3D { Position = offshore };
        Game.AddChild(stage);
        var storm = Game.GetNode<PatrolStorm>("Storm");
        float drift = storm.StandingGustDrift;
        try
        {
            storm.StandingGustDrift = 0;
            AddTestSurface(stage, new(0,-.5f,0), new(12,1,12));
            Player.PlaceVoyager(offshore + Vector3.Up * .07f, 0, .35f, Vector3.Zero);
            await CheckIndependentTuck(stage);
            Station.Ocean.SetConditions(new AirConditions(0, 26, 85));
            await Settle();
            Require(_body.SourceOf(Left) == KeeperHandPoseSource.Carry && _body.SourceOf(Right) == KeeperHandPoseSource.Carry,
                "Wind took a hand away from an equipped tool.");
            await Tap("keeper_stow_left");
            await Until(() => _body.SourceOf(Left) == KeeperHandPoseSource.Shield, "The free sleeve never shielded the face.");
            await CaptureState("shield");
            await CheckMovingRail(stage);
            await Tap("keeper_stow_left");
            await WaitHeld(_radio, _lamp);
        }
        finally
        {
            storm.StandingGustDrift = drift;
            Station.Ocean.SetConditions(new AirConditions(0, 0, 0));
            PlaceOnDock();
            stage.QueueFree();
        }
    }

    private async Task CheckIndependentTuck(Node3D stage)
    {
        await Settle();
        var clear = Player.ToLocal(_rightSocket.GlobalPosition);
        var other = Player.ToLocal(_leftSocket.GlobalPosition);
        // Position the ledge across the lamp's envelope below the current carry grip.
        var ledge = AddTestSurface(stage, clear + new Vector3(.02f, -.11f, .035f), new(.14f, .10f, .10f));
        try
        {
            await Until(() => Player.ToLocal(_rightSocket.GlobalPosition).Z > clear.Z + .105f,
                "A low obstruction did not retract the hanging lantern.");
            Require(Mathf.Abs(Player.ToLocal(_leftSocket.GlobalPosition).Z - other.Z) < .055f,
                "A right-side obstruction also pulled the radio back.");
        }
        finally { ledge.QueueFree(); }
        await Until(() => Mathf.Abs(Player.ToLocal(_rightSocket.GlobalPosition).Z - clear.Z) < .05f,
            "Clearing the ledge did not restore the carry position.");
    }

    private async Task CheckMovingRail(Node3D stage)
    {
        const float innerFace = -.40f, railWidth = .08f;
        var rail = AddTestSurface(stage, new(innerFace - railWidth/2,1.12f,0), new(railWidth,.86f,6));
        await Until(() => BracedAgainst(stage, innerFace), "The empty palm did not meet the windward rail.", 30);
        Require(Hands.GetHeld(Right) == _lamp && _body.SourceOf(Right) == KeeperHandPoseSource.Carry,
            "Bracing the left hand interrupted the carried lamp.");
        rail.Position += Vector3.Left * .06f;
        await Until(() => BracedAgainst(stage,innerFace - .06f), "The bracing palm did not follow the displaced rail.", 30);
        await CaptureState("brace");
        rail.QueueFree();
        await Until(() => _body.SourceOf(Left) != KeeperHandPoseSource.Brace, "A freed rail retained the palm.");
    }

    private bool BracedAgainst(Node3D stage, float railX) => _body.SourceOf(Left) == KeeperHandPoseSource.Brace &&
        Mathf.Abs(stage.ToLocal(_leftSocket.GlobalPosition).X - railX) < ContactTolerance;

    private static StaticBody3D AddTestSurface(Node3D parent, Vector3 center, Vector3 size)
    {
        var body = new StaticBody3D { Position = center };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
        body.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size },
            MaterialOverride = GD.Load<Material>("res://game/voyage/boat/deck_timber.tres") });
        parent.AddChild(body);
        return body;
    }

    private Task WaitHeld(HandheldItem left, HandheldItem right) => Until(
        () => Hands.GetHeld(Left) == left && Hands.GetHeld(Right) == right &&
            (left == null || GripError(Left,left) < GripTolerance) &&
            (right == null || GripError(Right,right) < GripTolerance),
        $"Expected held items {left?.Name.ToString() ?? "empty"} and {right?.Name.ToString() ?? "empty"}.");

    private async Task Until(Func<bool> check, string failure, int seconds = 4)
    {
        for (int i = 0; i < seconds * Engine.PhysicsTicksPerSecond; i++)
        {
            if (check()) return;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        throw new TimeoutException($"{failure} {DescribeHand(Left, _leftSocket)} {DescribeHand(Right, _rightSocket)}");
    }

    private string DescribeHand(KeeperHand hand, Node3D socket)
    {
        var moving = Hands.TryGetTransfer(hand, out var dock, out var weight);
        return $"{hand} assigned={Hands.GetEquipped(hand)?.Name}, held={Hands.GetHeld(hand)?.Name}, " +
            $"pose={_body.SourceOf(hand)}, transfer={moving}/{weight:F2}, palm={socket.GlobalPosition}, target={dock.Origin}.";
    }

    private static void SendAction(string action, bool pressed)
    {
        using var input = new InputEventAction { Action = action, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private void CheckArmSolve(bool measure)
    {
        var mannequin = GD.Load<PackedScene>("res://game/keeper/keeper.glb").Instantiate<Node3D>();
        mannequin.Visible = false;
        Root.AddChild(mannequin);
        try
        {
            var bones = mannequin.GetNode<Skeleton3D>("Skeleton3D");
            var left = new KeeperArmSolver(bones, Left);
            var right = new KeeperArmSolver(bones, Right);
            CheckReach(bones, left, Left, "L");
            CheckReach(bones, right, Right, "R");
            CheckFingers(bones, left, "L");
            CheckFingers(bones, right, "R");
            CheckSwimFingers(bones, left, Left);
            CheckSwimFingers(bones, right, Right);
            CheckGloveFit(bones, left);
            if (measure) ProfileArmSolve(left, right);
        }
        finally { mannequin.Free(); }
    }

    private static void CheckFingers(Skeleton3D bones, KeeperArmSolver arm, string suffix)
    {
        var index = bones.FindBone("Pad0" + suffix);
        var thumb = bones.FindBone("Pad4" + suffix);
        Require(index >= 0 && thumb >= 0, $"Missing glove pads in the {suffix} hand.");
        arm.Solve(arm.RestPalm, KeeperGrip.Cylinder, .009f, 0, 1);
        var slim = bones.GetBoneGlobalPose(index).Origin;
        arm.Solve(arm.RestPalm, KeeperGrip.Cylinder, .040f, 0, 1);
        Require(slim.DistanceTo(bones.GetBoneGlobalPose(index).Origin) > .001f, $"The {suffix} finger ignored handle radius.");
        arm.Solve(arm.RestPalm, KeeperGrip.SideGrip, .025f, 0, 1);
        var released = bones.GetBoneGlobalPose(thumb).Origin;
        arm.Solve(arm.RestPalm, KeeperGrip.SideGrip, .025f, 1, 1);
        Require(released.DistanceTo(bones.GetBoneGlobalPose(thumb).Origin) > .0005f, $"PTT did not move the {suffix} thumb.");
    }

    private static void CheckReach(Skeleton3D bones, KeeperArmSolver arm, KeeperHand side, string suffix)
    {
        var wrist = bones.FindBone("Hand" + suffix);
        var shoulder = bones.FindBone("Arm" + suffix);
        var elbow = bones.FindBone("Forearm" + suffix);
        var localGrip = bones.GetBoneGlobalRest(wrist).AffineInverse() * arm.RestPalm;
        var target = arm.RestPalm;
        target.Origin += new Vector3(.015f, .035f, .05f);
        target.Basis = new Basis(Vector3.Up,.16f) * target.Basis;
        arm.Solve(target, KeeperGrip.Cylinder, .018f, 0, 1);
        var actual = bones.GetBoneGlobalPose(wrist) * localGrip;
        Require(actual.Origin.DistanceTo(target.Origin) < .001f, $"{side} IK missed a reachable grip by {actual.Origin.DistanceTo(target.Origin):F5} m.");
        Require(actual.Basis.GetRotationQuaternion().AngleTo(target.Basis.GetRotationQuaternion()) < .03f,
            $"{side} wrist did not match the reachable grip orientation.");
        var upper = bones.GetBoneGlobalRest(shoulder).Origin.DistanceTo(bones.GetBoneGlobalRest(elbow).Origin);
        var lower = bones.GetBoneGlobalRest(elbow).Origin.DistanceTo(bones.GetBoneGlobalRest(wrist).Origin);
        target.Origin += Vector3.Forward * 2f;
        arm.Solve(target, KeeperGrip.Palm, .03f, 0, 1);
        var span = bones.GetBoneGlobalPose(shoulder).Origin.DistanceTo(bones.GetBoneGlobalPose(wrist).Origin);
        Require(float.IsFinite(span) && span < upper + lower, $"{side} overextended or produced an invalid wrist.");
    }

    private static void CheckSwimFingers(Skeleton3D bones, KeeperArmSolver arm, KeeperHand hand)
    {
        string suffix = hand == Left ? "L" : "R";
        int wrist = bones.FindBone("Hand" + suffix);
        float glideFlex = 0;
        foreach (float cup in new[] { 0f, .5f, 1f })
        {
            arm.Solve(arm.RestPalm, KeeperGrip.Swim, 0, 0, 1, swimCup: cup);
            var pose = bones.GetBoneGlobalPose(wrist);
            var palmFace = pose.Basis * (hand == Left ? Vector3.Right : Vector3.Down);
            var thumbSide = pose.Basis * (hand == Left ? Vector3.Up : Vector3.Left);
            float flex = 0;
            for (int i = 0; i < 5; i++)
            {
                Vector3 Joint(string bone) => bones.GetBoneGlobalPose(bones.FindBone($"{bone}{i}{suffix}")).Origin;
                var root = Joint("Digit");
                var first = root.DirectionTo(Joint("Middle"));
                var second = Joint("Middle").DirectionTo(Joint("Tip"));
                var last = Joint("Tip").DirectionTo(Joint("Pad"));
                Require(first.Dot(palmFace) > .02f && (second-first).Dot(palmFace) > .025f &&
                    (last-second).Dot(palmFace) > .025f, $"{suffix} digit {i} bends back at swim cup {cup}.");
                if (i == 4)
                {
                    var index = bones.GetBoneGlobalPose(bones.FindBone("Digit0" + suffix)).Origin;
                    Require((Joint("Pad") - index).Dot(thumbSide) > .009f, $"The swimming {suffix} thumb hid under the palm.");
                }
                flex += last.Dot(palmFace);
            }
            if (cup > 0) Require(flex > glideFlex + .65f, "The glove did not cup on the catch.");
            glideFlex = flex;
        }
    }

    private static void CheckGloveFit(Skeleton3D bones, KeeperArmSolver left)
    {
        float Length(int digit, string side) => new[] { "Middle", "Tip", "Pad" }.Sum(
            name => bones.GetBoneRest(bones.FindBone($"{name}{digit}{side}")).Origin.Length());
        for (int i = 0; i < 5; i++)
            Require(Mathf.Abs(Length(i, "L") - Length(i, "R")) < .005f, $"Mismatched glove lengths on digit {i}.");
        foreach (var (grip, radius) in new[] { (KeeperGrip.Cylinder, .018f), (KeeperGrip.Handle, .0046f) })
        {
            left.Solve(left.RestPalm, grip, radius, 0, 1);
            var wrist = bones.GetBoneGlobalPose(bones.FindBone("HandL")).AffineInverse();
            for (int i = 0; i < 4; i++)
            {
                var pad = wrist * bones.GetBoneGlobalPose(bones.FindBone($"Pad{i}L")).Origin;
                var offset = pad - KeeperArmSolver.SocketOffset(Left);
                float gap = new Vector2(offset.X, offset.Z).Length() - radius;
                Require(Mathf.Abs(gap - .004f) < .001f, $"Left finger {i} missed {grip} by {gap:F3} m.");
            }
        }
    }

    private static void ProfileArmSolve(KeeperArmSolver left, KeeperArmSolver right)
    {
        SolveFrames(left, right, 300);
        long start = Stopwatch.GetTimestamp();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        const int pairs = 3000;
        SolveFrames(left, right, pairs);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        var duration = Stopwatch.GetElapsedTime(start);
        GD.Print($"Isolated solver: {pairs} arm pairs, {duration.TotalMicroseconds / pairs:F2} us/pair, {allocated} managed bytes.");
    }

    private static void SolveFrames(KeeperArmSolver left, KeeperArmSolver right, int pairs)
    {
        for (int i = 0; i < pairs; i++)
        {
            var a = left.RestPalm;
            var b = right.RestPalm;
            float movement = .025f * Mathf.Sin(i * .091f);
            a.Origin.Y += movement;
            b.Origin.Z -= movement;
            left.Solve(a, KeeperGrip.SideGrip, .03f, 0, .75f);
            right.Solve(b, KeeperGrip.Handle, .005f, 0, .75f);
        }
    }

    private async Task Settle()
    {
        for (int i = 0; i < 25; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private void ConfigureCapture()
    {
        Require(RenderingServer.GetRenderingDevice() != null, "Pass --capture with a Forward+ graphics device.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
        Root.ContentScaleSize = new(1280,720);
        Root.Size = Root.ContentScaleSize;
        Root.Scaling3DScale = 1;
    }

    private async Task CaptureState(string name)
    {
        if (!_capture) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        WriteImage(name);
    }

    private async Task Capture(Vector3 feet)
    {
        Require(Station.SetWeatherPreset(WeatherPreset.SeaBreeze) == Error.Ok, "Cannot stage the harbour.");
        Require(Station.Clock.SetRateMultiplier(0) == Error.Ok && Station.Clock.SetHour(15.5f) == Error.Ok, "Cannot set harbour light.");
        float yaw = Player.GlobalRotation.Y + Mathf.Pi;
        Player.PlaceVoyager(feet,yaw,0,Vector3.Zero);
        await SaveFrame("carry");
        Require(Station.Clock.SetHour(17.25f) == Error.Ok, "Cannot set dusk light.");
        await SaveFrame("dusk");
        Require(Station.Clock.SetHour(15.5f) == Error.Ok, "Cannot restore afternoon light.");
        Player.PlaceVoyager(feet,yaw,Mathf.DegToRad(-74),Vector3.Zero);
        await SaveFrame("boots");
        Player.PlaceVoyager(feet,yaw,0,Vector3.Zero);
        var portrait = new Camera3D { Fov = 48 };
        Game.AddChild(portrait);
        portrait.LookAtFromPosition(Player.ToGlobal(new(.81f,1.29f,-2.52f)),Player.ToGlobal(new(0,.91f,0)));
        portrait.MakeCurrent();
        await SaveFrame("keeper");
        Player.Lens.MakeCurrent();
        portrait.QueueFree();
        if (OS.GetCmdlineUserArgs().Contains("--motion"))
        {
            await CaptureHandTransfer();
            await CaptureWalk(feet);
        }
    }

    private async Task CaptureHandTransfer()
    {
        await Tap("keeper_swap");
        for (int frame = 0; frame < 36; frame++)
        {
            for (int tick = 0; tick < 3; tick++) await ToSignal(this, SignalName.PhysicsFrame);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            WriteImage($"transfer-{frame:D2}");
        }
        await WaitHeld(_lamp, _radio);
        await Tap("keeper_swap");
        await WaitHeld(_radio, _lamp);
    }

    private async Task CaptureWalk(Vector3 feet)
    {
        var inland = new Vector3(-42, feet.Y, 45);
        var start = feet.Lerp(inland, .78f);
        var direction = start.DirectionTo(feet);
        Player.PlaceVoyager(start, Mathf.Atan2(-direction.X, -direction.Z), -.04f, Vector3.Zero);
        await Settle();
        Input.ActionPress("survey_forward");
        try
        {
            for (int frame = 0; frame < 40; frame++)
            {
                for (int tick = 0; tick < 3; tick++) await ToSignal(this, SignalName.PhysicsFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                WriteImage($"walk-{frame:D2}");
            }
        }
        finally { Input.ActionRelease("survey_forward"); }
    }

    private async Task SaveFrame(string name)
    {
        await Settle();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        WriteImage(name);
    }

    private void WriteImage(string name)
    {
        var folder = ProjectSettings.GlobalizePath("res://.godot/keeper-review");
        Directory.CreateDirectory(folder);
        using var image = SdrReferenceCapture.Read(Root);
        Require(image.SavePng(Path.Combine(folder, name + ".png")) == Error.Ok, $"Could not capture {name}.");
    }
}
