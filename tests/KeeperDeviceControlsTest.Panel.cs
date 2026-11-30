using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class KeeperDeviceControlsTest
{
    private const float NeutralWristBendDegrees = 10f;
    private const float ThrottleWristBendDegrees = 34f;
    private const float ThrottleThumbTiltDegrees = 3f;
    private const float ThrottlePalmDriftMeters = .008f;
    private Marker3D ThrottleGripAnchor => Boat.GetNode<Marker3D>("Deck/Throttle/Travel/Grip");

    private void PanelKey(bool down)
    {
        using var key = new InputEventKey { PhysicalKeycode = Key.Space, Pressed = down };
        Root.PushInput(key, true);
    }

    private Vector2 HoverButton(HelmButton key)
    {
        var cap = Boat.Panel.GetNode<MeshInstance3D>($"{key}/Cap");
        return HoverAt(cap.GetGlobalTransformInterpolated() * new Vector3(0, 0, .010f));
    }

    private Vector2 HoverAt(Vector3 worldPosition)
    {
        var screen = Player.Lens.UnprojectPosition(worldPosition);
        MovePanelPointer(screen);
        return screen;
    }

    private void MovePanelPointer(Vector2 screen)
    {
        if (DisplayServer.GetName() != "headless") Root.WarpMouse(screen);
        using var motion = new InputEventMouseMotion { Position = screen };
        Root.PushInput(motion, true);
    }

    private void ClickPanel(Vector2 screen)
    {
        PanelMouse(screen, true);
        PanelMouse(screen, false);
    }

    private async Task CheckAuxiliaryPanel()
    {
        PanelKey(true);
        await Ticks(24);
        var pane = Boat.GetNode<BoatWindscreen>("Deck/Windshield");
        ClickPanel(await InspectRow(HelmButton.Wiper, "雨刮"));
        await Ticks(54);
        Require(pane.Mode == WiperMode.Low, "The wiper button must cycle the installed wiper.");
        ClickPanel(await InspectRow(HelmButton.Defrost, "开启除雾"));
        await Ticks(54);
        Require(pane.Defrost, "The defrost button must start the installed blower.");
        await CheckPumpButton();
        PanelKey(false);
    }

    private async Task CheckPumpButton()
    {
        bool held = false;
        void Follow(bool down) => held = down;
        Boat.Panel.ManualPump += Follow;
        try
        {
            var screen = await InspectRow(HelmButton.Bilge, "手动抽水");
            PanelMouse(screen, true);
            await Ticks(60);
            Require(held, "Holding the physical pump button must activate the pump.");
            PanelMouse(screen, false);
            Require(!held, "Releasing the physical pump button must stop manual pumping.");
        }
        finally { Boat.Panel.ManualPump -= Follow; }
    }

    private async Task CheckDeckGrips()
    {
        PanelKey(true);
        await Ticks(24);
        await CheckAimGrip();
        await CheckHornGrip();
        PanelKey(false);
        await Ticks(60);
    }

    private async Task CheckAimGrip()
    {
        var lamp = Boat.DeckDevices;
        var position = lamp.AimGrip.GetGlobalTransformInterpolated().Origin;
        Require(Player.Lens.IsPositionInFrustum(position), "The hand crank must be visible in the helm panel view.");
        var screen = HoverAt(position);
        Require(Player.HelmPanelPrompt.Contains("转动探照灯"), $"The helm pointer at the searchlight crank gives {Player.HelmPanelPrompt}.");
        PanelMouse(screen, true);
        await Ticks(36);
        CheckAnchor(KeeperHand.Right, lamp.AimGrip);
        using var drag = new InputEventMouseMotion { Position = screen, ScreenRelative = new(85, -30) };
        Root.PushInput(drag, true);
        Require(lamp.Aim.Length() > 0.05f, "Dragging the crank must turn the live searchlight.");
        PanelMouse(screen, false);
        await Ticks(34);
    }

    private async Task CheckHornGrip()
    {
        var lamp = Boat.DeckDevices;
        var position = lamp.HornGrip.GetGlobalTransformInterpolated().Origin;
        Require(Player.Lens.IsPositionInFrustum(position), "The horn weight must be visible in the helm panel view.");
        var screen = HoverAt(position);
        Require(Player.HelmPanelPrompt.Contains("拉响雾笛"), $"The helm pointer at the horn weight gives {Player.HelmPanelPrompt}.");
        int sounds = 0;
        void Count(Vector3 _) => sounds++;
        lamp.HornSounded += Count;
        try
        {
            PanelMouse(screen, true);
            await Ticks(90);
            CheckAnchor(KeeperHand.Left, lamp.HornGrip);
            Require(sounds == 1, $"One pull sounded the horn {sounds} times.");
        }
        finally { lamp.HornSounded -= Count; PanelMouse(screen, false); }
    }

    private void PanelMouse(Vector2 screen, bool down)
    {
        using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = screen, Pressed = down };
        Root.PushInput(click, true);
    }

    private void CheckPanelTriggerOwnership()
    {
        PanelKey(true);
        try
        {
            SendRightTrigger(1);
            Require(Player.UsingHelmPanel && Player.ReadHelm().LeversReleased, "The panel must own the trigger while open.");
            PanelKey(false);
            Require(!Player.UsingHelmPanel && Player.ReadHelm().LeversReleased,
                $"A trigger pressed at the panel engaged throttle after closing. Intent {Player.ReadHelm()}.");
        }
        finally
        {
            PanelKey(false);
            SendRightTrigger(0);
        }
    }

    private async Task CheckPanelReleasesMouseGrip()
    {
        SendButton(MouseButton.Right, true);
        try
        {
            PanelKey(true);
            SendRightTrigger(1);
            SendButton(MouseButton.Right, false);
            PanelKey(false);
            SendRightTrigger(0);
            SendButton(MouseButton.Right, true);
            Input.ActionPress(LookUp);
            await Ticks(12);
            Require(Player.ReadHelm().LeverTarget is > .1f, "The panel swallowed the mouse release and blocked a fresh throttle grip.");
        }
        finally
        {
            Input.ActionRelease(LookUp);
            SendButton(MouseButton.Right, false);
            PanelKey(false);
            SendRightTrigger(0);
        }
        await Ticks(35);
    }

    private static void SendRightTrigger(float value)
    {
        using var input = new InputEventJoypadMotion { Axis = JoyAxis.TriggerRight, AxisValue = value };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private async Task CheckHelmPanel()
    {
        await CheckThrottleTravel();
        PanelKey(true);
        Require(Player.UsingHelmPanel && !Boat.Panel.Powered, "Space must open an unpowered dashboard.");
        CheckPanelThrottleCut();
        await CheckGripRelease();
        await CheckPhysicalPress();
        await CheckRowArc(HelmButton.Searchlight, HelmButton.Sounding);
        await CheckRowArc(HelmButton.Sounding, HelmButton.Searchlight);
        await CheckPanelInstrumentCommands();
        await CheckCancelledPress();
        await CheckPauseDuringPress();
    }

    private void CheckPanelThrottleCut()
    {
        Input.ActionPress("survey_forward");
        try { Require(Player.ReadHelm().LeverRate > .9f, "The panel must leave forward lever control available."); }
        finally { Input.ActionRelease("survey_forward"); }
        Input.ActionPress("survey_back");
        try { Require(Player.ReadHelm().LeverRate < -.9f, "Panel operation must leave the pilot free to pull back the lever."); }
        finally { Input.ActionRelease("survey_back"); }
    }

    private async Task CheckPanelInstrumentCommands()
    {
        Player.ShowButtonHints = false;
        var sounding = await InspectRow(HelmButton.Sounding, "测深");
        Require(Player.HelmPanelPrompt == "发出测深脉冲", "Disabling button hints must keep the active panel action.");
        ClickPanel(sounding);
        await Ticks(72);
        var prompt = Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").GetChild<Label>(0);
        Require(prompt.Text.Contains("水深"), "The echo sounder must report depth on the helm display.");
        Player.ShowButtonHints = true;
        var callsign = Boat.BearingReceiver.GetNode<Label3D>("Callsign");
        string before = callsign.Text;
        ClickPanel(await InspectRow(HelmButton.Bearing, "切换测向"));
        await Ticks(72);
        Require(callsign.Text != before, "The bearing key must retune the actual receiver.");
        ClickPanel(HoverButton(HelmButton.Bearing));
        await Ticks(72);
    }

    private async Task CheckGripRelease()
    {
        MovePanelPointer(Vector2.One);
        await Ticks(34);
        var held = await ReadGripOpening();
        HoverButton(HelmButton.Sounding);
        await Ticks(9);
        var opening = await ReadGripOpening();
        float extension = opening.FingerSpan - held.FingerSpan, rise = opening.WristHeight - held.WristHeight;
        GD.Print($"Helm grip release: finger opened {extension * 1000:F1} mm, wrist rose {rise * 1000:F1} mm.");
        Require(extension > .008f && rise < .026f, "The glove must open before the wrist lifts over the lever.");
    }

    private async Task<(float FingerSpan, float WristHeight)> ReadGripOpening()
    {
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        await ToSignal(rig, Skeleton3D.SignalName.SkeletonUpdated);
        var wrist = rig.GetBoneGlobalPose(rig.FindBone("HandR")).Origin;
        var index = rig.GetBoneGlobalPose(rig.FindBone("Pad0R")).Origin;
        return (wrist.DistanceTo(index), wrist.Y);
    }

    private async Task CheckCancelledPress()
    {
        var cap = Boat.Panel.GetNode<MeshInstance3D>("Searchlight/Cap");
        float rest = cap.Position.Z;
        ClickPanel(await InspectRow(HelmButton.Searchlight, "关闭远光灯"));
        await WaitForCapToMove(cap, rest);
        PanelKey(false);
        await Ticks(3);
        PanelKey(true);
        await Ticks(34);
        Require(Player.UsingHelmPanel && Boat.Panel.Powered && Mathf.IsEqualApprox(cap.Position.Z, rest),
            "Quickly reopening the panel must release the old cap without completing its press.");
    }

    private async Task CheckPauseDuringPress()
    {
        var cap = Boat.Panel.GetNode<MeshInstance3D>("Searchlight/Cap");
        float rest = cap.Position.Z;
        ClickPanel(await InspectRow(HelmButton.Searchlight, "关闭远光灯"));
        await WaitForCapToMove(cap, rest);
        TapPause();
        var menu = Game.GetNode<CanvasLayer>("PatrolBreak");
        for (int frame = 0; frame < 30 && !menu.Visible; frame++) await ToSignal(this, SignalName.ProcessFrame);
        Require(Paused && menu.Visible && !Player.UsingHelmPanel && Boat.Panel.Powered && Mathf.IsEqualApprox(cap.Position.Z, rest),
            "Entering the pause menu must reset the moving cap.");
        TapPause();
        await Ticks(55);
        var grip = ThrottleGripAnchor;
        CheckAnchor(KeeperHand.Right, grip);
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        await ToSignal(rig, Skeleton3D.SignalName.SkeletonUpdated);
        var palm = rig.GetGlobalTransformInterpolated() * (rig.GetBoneGlobalPose(rig.FindBone("HandR")) *
            KeeperArmSolver.SocketOffset(KeeperHand.Right));
        Require(palm.DistanceTo(grip.GetGlobalTransformInterpolated().Origin) < .008f,
            "After resuming, the posed right glove must settle back onto the live throttle.");
    }

    private async Task WaitForCapToMove(MeshInstance3D cap, float rest)
    {
        for (int i = 0; i < 32 && rest - cap.Position.Z < .0006f; i++) await Ticks(1);
        Require(rest - cap.Position.Z is > .0005f and < .007f, "Expected to interrupt a cap partway through its travel.");
    }

    private void TapPause()
    {
        foreach (bool down in new[] { true, false })
        {
            using var key = new InputEventKey { PhysicalKeycode = Key.Escape, Keycode = Key.Escape, Pressed = down };
            Root.PushInput(key, true);
        }
    }

    private async Task CheckThrottleTravel()
    {
        var grip = ThrottleGripAnchor;
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        var probe = new ThrottleGripProbe(rig, grip);
        rig.SkeletonUpdated += probe.Observe;
        try
        {
            await Ticks(2);
            Require(probe.Samples > 0 && probe.Peak.WristBend < NeutralWristBendDegrees,
                $"The wrist must follow the forearm in neutral. Bend: {probe.Peak.WristBend:F1}°.");
            GD.Print($"Neutral throttle wrist bend: {probe.Peak.WristBend:F1}°.");
            await CheckThrottleRange(grip);
        }
        finally { rig.SkeletonUpdated -= probe.Observe; }
        probe.RequireStable("through full throw");
    }

    private async Task CheckThrottleRange(Marker3D grip)
    {
        const float MinimumTravelMeters = .08f;
        const float ButtonDepthClearanceMeters = .06f, ButtonHeightClearanceMeters = .12f;
        var neutral = Boat.ToLocal(grip.GlobalPosition);
        Require(Mathf.Abs(grip.GlobalBasis.Z.Dot(Boat.GlobalBasis.Y)) > .995f, "The neutral grip must be upright.");
        await CaptureThrottleGrip(grip, "neutral");
        var ahead = await ThrottleAt("survey_forward", grip, "ahead");
        var reverse = await ThrottleAt("survey_back", grip, "astern");
        Require(ahead.Z < neutral.Z - MinimumTravelMeters && reverse.Z > neutral.Z + MinimumTravelMeters,
            "The lever must push forward and pull aft.");
        var bottom = Boat.ToLocal(Boat.Panel.GetNode<Node3D>("Bearing").GlobalPosition);
        Require(ahead.Z > bottom.Z + ButtonDepthClearanceMeters && neutral.Y < bottom.Y - ButtonHeightClearanceMeters,
            "The lever sweep must clear the bottom button.");
        await Ticks(35);
    }

    private readonly record struct ThrottlePose(float PalmDrift, float WristBend, float ThumbTilt)
    {
        internal ThrottlePose Maximum(ThrottlePose other) => new(Mathf.Max(PalmDrift, other.PalmDrift),
            Mathf.Max(WristBend, other.WristBend), Mathf.Max(ThumbTilt, other.ThumbTilt));
    }

    private sealed class ThrottleGripProbe(Skeleton3D rig, Marker3D grip)
    {
        private readonly int _wrist = KeeperBody.RequireBone(rig, "HandR");
        private readonly int _elbow = KeeperBody.RequireBone(rig, "ForearmR");
        internal int Samples { get; private set; }
        internal ThrottlePose Peak { get; private set; }

        internal void Observe()
        {
            var wrist = rig.GetBoneGlobalPose(_wrist);
            var elbow = rig.GetBoneGlobalPose(_elbow).Origin;
            var toWorld = rig.GetGlobalTransformInterpolated();
            var palm = toWorld * (wrist * KeeperArmSolver.SocketOffset(KeeperHand.Right));
            var anchor = grip.GetGlobalTransformInterpolated();
            float bend = Mathf.RadToDeg(elbow.DirectionTo(wrist.Origin).AngleTo(-wrist.Basis.Z));
            var thumb = toWorld.Basis * (wrist.Basis * KeeperArmSolver.ThumbSide(KeeperHand.Right));
            float tilt = Mathf.RadToDeg(thumb.AngleTo(-anchor.Basis.Z));
            Peak = Peak.Maximum(new(palm.DistanceTo(anchor.Origin), bend, tilt));
            Samples++;
        }

        internal void RequireStable(string movement)
        {
            var (drift, bend, thumbTilt) = Peak;
            string report = $"Throttle {movement}: {Samples} poses, palm drift {drift * 1000:F1} mm, " +
                $"wrist bend {bend:F1}°, thumb tilt {thumbTilt:F1}°.";
            Require(Samples > 0 && drift < ThrottlePalmDriftMeters && bend < ThrottleWristBendDegrees &&
                thumbTilt < ThrottleThumbTiltDegrees, report);
            GD.Print(report);
        }
    }

    private async Task CaptureThrottleGrip(Marker3D grip, string position)
    {
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture-panel") < 0) return;
        float yaw = Player.VoyageYaw, pitch = Player.VoyagePitch;
        var focus = grip.GlobalPosition.Lerp(Boat.Panel.GlobalPosition, .36f);
        var aim = (focus - Player.Lens.GlobalPosition).Normalized();
        Player.TakeHelm(Boat.Seat, Mathf.Atan2(-aim.X, -aim.Z), Mathf.Asin(aim.Y));
        await Ticks(24);
        await CapturePanelView($"throttle-{position}");
        Player.TakeHelm(Boat.Seat, yaw, pitch);
        await Ticks(24);
    }

    private async Task<Vector3> ThrottleAt(string action, Marker3D grip, string position)
    {
        Input.ActionPress(action);
        try
        {
            await Ticks(40);
            await CaptureThrottleGrip(grip, position);
            return Boat.ToLocal(grip.GlobalPosition);
        }
        finally { Input.ActionRelease(action); }
    }

    private async Task CheckRowArc(HelmButton from, HelmButton to)
    {
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int finger = rig.FindBone("Pad0R");
        Vector3 pad = default;
        float peak = float.NegativeInfinity;
        void Observe()
        {
            var world = rig.GetGlobalTransformInterpolated() * rig.GetBoneGlobalPose(finger).Origin;
            pad = Boat.Panel.GetGlobalTransformInterpolated().AffineInverse() * world;
            peak = Mathf.Max(peak, pad.Z);
        }
        rig.SkeletonUpdated += Observe;
        try
        {
            await Ticks(8);
            var start = pad;
            HoverButton(to);
            await Ticks(9);
            float traverse = Mathf.Abs(pad.Y - start.Y);
            await Ticks(48);
            GD.Print($"Panel {from} to {to}: lift {(peak-start.Z)*1000:F1} mm, early travel {traverse*1000:F1} mm.");
            Require(peak > Mathf.Max(start.Z, pad.Z) + .012f && traverse > .015f &&
                Mathf.Abs(pad.Y - Boat.Panel.KeyCenter(to).Y) < .007f, "The fingertip must arc outward and settle on the next row.");
        }
        finally { rig.SkeletonUpdated -= Observe; }
    }

    private async Task<Vector2> InspectRow(HelmButton key, string action)
    {
        var screen = HoverButton(key);
        await Ticks(54);
        Require(Player.HelmPanelPrompt.Contains(action), $"Row {key} at {screen} yielded {Player.HelmPanelPrompt}.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture-panel") >= 0)
        {
            Require(Input.MouseMode == Input.MouseModeEnum.Visible, "The panel must release the OS pointer.");
            await CapturePanelView(key.ToString());
        }
        return screen;
    }

    private async Task CapturePanelView(string name)
    {
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture-panel") < 0) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        if (image.SavePng($"res://.godot/helm-panel-{name}.png") != Error.Ok)
            throw new IOException("Could not save the helm panel frame.");
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private async Task CheckPhysicalPress()
    {
        var screen = await InspectRow(HelmButton.Searchlight, "打开远光灯");
        var cap = Boat.Panel.GetNode<MeshInstance3D>("Searchlight/Cap");
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        float rest = cap.Position.Z, wheelDrift = 0;
        int dwellFrames = 0;
        PanelPressSample? fired = null;
        void Measure()
        {
            var sample = ReadPanelPress(rig, cap, rest);
            wheelDrift = Mathf.Max(wheelDrift, sample.WheelDrift);
            if (!Boat.Panel.Powered) return;
            fired ??= sample;
            if (sample.Travel > .0075f) dwellFrames++;
        }
        rig.SkeletonUpdated += Measure;
        try { PanelMouse(screen, true); await Ticks(65); }
        finally { rig.SkeletonUpdated -= Measure; PanelMouse(screen, false); }
        ReportPhysicalPress(fired, dwellFrames, wheelDrift);
        Require(Boat.Panel.Powered && Player.HelmPanelPrompt.Contains("关闭远光灯"),
            "A held click must switch the searchlight once and update its action.");
    }

    private readonly record struct PanelPressSample(float Travel, float PadGap, float WheelDrift);

    private PanelPressSample ReadPanelPress(Skeleton3D rig, Node3D cap, float rest)
    {
        var toWorld = rig.GetGlobalTransformInterpolated();
        var pad = toWorld * rig.GetBoneGlobalPose(rig.FindBone("Pad0R")).Origin;
        var face = cap.GetGlobalTransformInterpolated() * new Vector3(.022f, 0, .010f);
        var palm = toWorld * (rig.GetBoneGlobalPose(rig.FindBone("HandL")) * KeeperArmSolver.SocketOffset(KeeperHand.Left));
        return new(rest - cap.Position.Z, pad.DistanceTo(face), palm.DistanceTo(Boat.HelmContact(KeeperHand.Left).WorldPalm.Origin));
    }

    private static void ReportPhysicalPress(PanelPressSample? fired, int dwellFrames, float wheelDrift)
    {
        Require(fired.HasValue, "The physical searchlight switch never fired.");
        var sample = fired.Value;
        GD.Print($"Helm switch: {sample.Travel * 1000:F1} mm of travel, pad gap {sample.PadGap * 1000:F1} mm, " +
            $"{dwellFrames} frames at full travel, wheel drift {wheelDrift * 1000:F1} mm.");
        Require(sample.Travel > .0075f && sample.PadGap < .009f && dwellFrames >= 4 && wheelDrift < .004f,
            "The index must meet the fully depressed cap as it switches and dwell while the other glove holds the wheel.");
    }
}
