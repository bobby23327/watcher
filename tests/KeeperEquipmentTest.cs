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
            PlaceOnDock();
            await FindEquippedTools();
            CheckReplacement();
            await CheckSwapAndUse();
            await CheckEmptySlot();
            await CheckInterruptedSwap();
            await Settle();
            CheckPendulum();
            await CheckHelm();
            await CheckSwimming();
            await CheckBench();
            PlaceOnDock();
            if (_capture) await Capture(Dock);
            GD.Print("Keeper grip, transfer, controls, pendulum, water, helm and bench checks passed.");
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
        await Tap("keeper_swap");
        await WaitHeld(_lamp, _radio);
        CheckGrip(Left, _lamp);
        CheckGrip(Right, _radio);
        SendAction("keeper_use_right", true);
        try { await Until(() => _radio.ThumbPress > .50f, "Right-hand PTT did not depress after swapping."); }
        finally { SendAction("keeper_use_right", false); }
        await Until(() => _radio.ThumbPress < .05f, "Released PTT stayed depressed.");
        var wick = _lamp.GetNode<Light3D>("Wick");
        bool initiallyLit = wick.Visible;
        await Tap("keeper_use_left");
        Require(wick.Visible != initiallyLit, "The left-hand use action did not switch the lantern.");
        await Tap("keeper_use_left");
        Require(wick.Visible == initiallyLit, "The lantern failed to switch back.");
        await Tap("keeper_swap");
        await WaitHeld(_radio, _lamp);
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

    private void CheckGrip(KeeperHand side, HandheldItem item)
    {
        bool left = side == Left;
        var grip = item.GetNode<Marker3D>(left ? "LeftGrip" : "RightGrip");
        var socket = left ? _leftSocket : _rightSocket;
        Require(grip.GlobalPosition.DistanceTo(socket.GlobalPosition) < GripTolerance,
            $"{item.Name} lost its {side} grip. Grip {grip.GlobalPosition}, palm {socket.GlobalPosition}.");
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
        await Until(() => Player.Piloting, "E from deck did not reach the helm.");
        await WaitHeld(null, null);
        await Until(() => TouchingDevice(Left) && TouchingDevice(Right), "The helm and throttle never met both palms.");
        await CaptureState("helm");
        RequireStowed(_radio);
        RequireStowed(_lamp);
        await Tap("patrol_interact");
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
        Input.ActionPress("survey_descend");
        try { await Until(() => Player.CurrentMedium == SurveyWalker.Medium.Diving && Player.WaterDepth > SurveyWalker.EyeHeight,
            "Descending never reached diving depth."); }
        finally { Input.ActionRelease("survey_descend"); }
        Require(BothHandsSwimming(), "Diving interrupted the swim stroke.");
        await CaptureState("dive");
        Input.ActionPress("survey_rise");
        try { await Until(() => Player.CurrentMedium == SurveyWalker.Medium.Surface, "The swimmer did not surface."); }
        finally { Input.ActionRelease("survey_rise"); }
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
            var other = TouchingDevice(Left) ? Right : Left;
            Require(Hands.GetHeld(other) == Hands.GetEquipped(other), "The diesel control took both hands.");
            await CaptureState("workbench");
        }
        finally { SendAction("voyage_beacon", false); }
        await WaitHeld(_radio, _lamp);
    }

    private Task WaitHeld(HandheldItem left, HandheldItem right) => Until(
        () => Hands.GetHeld(Left) == left && Hands.GetHeld(Right) == right,
        $"Expected held items {left?.Name.ToString() ?? "empty"} and {right?.Name.ToString() ?? "empty"}.");

    private async Task Until(Func<bool> check, string failure)
    {
        for (int i = 0; i < 4 * Engine.PhysicsTicksPerSecond; i++)
        {
            if (check()) return;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        throw new TimeoutException(failure);
    }

    private static void SendAction(string action, bool pressed)
    {
        using var input = new InputEventAction { Action = action, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private static void CheckArmSolve(bool measure)
    {
        var mannequin = GD.Load<PackedScene>("res://game/keeper/keeper.glb").Instantiate<Node3D>();
        try
        {
            var bones = mannequin.GetNode<Skeleton3D>("Skeleton3D");
            var left = new KeeperArmSolver(bones, Left);
            var right = new KeeperArmSolver(bones, Right);
            CheckReach(bones, left, Left, "L");
            CheckReach(bones, right, Right, "R");
            if (measure) ProfileArmSolve(left, right);
        }
        finally { mannequin.Free(); }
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
