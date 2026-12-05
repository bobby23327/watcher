using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperDeviceControlsTest
{
    private const float NeutralWristBendDegrees = 10f;
    private const float ThrottleWristBendDegrees = 34f;
    private const float ThrottleThumbTiltDegrees = 3f;
    private const float ThrottlePalmDriftMeters = .008f;
    private const float DeckFingerTravelMeters = .008f;
    private const float DeckOpenPalmGapMeters = .020f;
    private const float DeckClearanceMeters = .050f;
    private const int DeckGripOpenTicks = 5, DeckGripTravelTicks = 8, DeckGripSettleTicks = 35;
    private Marker3D ThrottleGripAnchor => Boat.GetNode<Marker3D>("Deck/Throttle/Travel/Grip");

    private void PanelKey(bool down)
    {
        using var key = new InputEventKey { PhysicalKeycode = Key.Tab, Pressed = down };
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
        Require(Player.UsingHelmPanel, "A fresh Tab press must reopen the helm panel after pause.");
        await Ticks(24);
        var pane = Boat.GetNode<BoatWindscreen>("Deck/Windshield");
        ClickPanel(await InspectRow(HelmButton.Wiper, "雨刮"));
        await Ticks(54);
        Require(pane.Mode == WiperMode.Low, "The wiper button must cycle the installed wiper.");
        ClickPanel(await InspectRow(HelmButton.Defrost, "开启除雾"));
        await Ticks(54);
        Require(pane.Defrost, "The defrost button must start the installed blower.");
        await CheckDisabledPumpButton();
        PanelKey(false);
    }

    private async Task CheckDisabledPumpButton()
    {
        bool held = false;
        void Follow(bool down) => held = down;
        Boat.Panel.ManualPump += Follow;
        try
        {
            var screen = HoverButton(HelmButton.Bilge);
            Require(Boat.Panel.KeyAt(Player.Lens, screen) != HelmButton.Bilge, "The inactive pump must not be selectable.");
            PanelMouse(screen, true);
            await Ticks(60);
            Require(!held, "Holding the inactive pump button triggered pumping.");
            PanelMouse(screen, false);
        }
        finally { Boat.Panel.ManualPump -= Follow; }
    }

    private async Task CheckDeckGrips()
    {
        PanelKey(true);
        MovePanelPointer(Vector2.One);
        const int PumpReleaseAndRegripTicks = 75;
        await Ticks(PumpReleaseAndRegripTicks);
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        var devices = Boat.DeckDevices;
        Require(devices.GetNodeOrNull("AimStand") == null && devices.GetNodeOrNull("AimPivot") == null,
            "The old clipping searchlight crank must be removed.");
        await CheckHornGrip(new(Boat, rig, KeeperHand.Left, devices.HornGrip));
        PanelKey(false);
        await Ticks(60);
    }

    private async Task CheckHornGrip(DeckGripProbe grip)
    {
        var horn = Boat.DeckDevices;
        var screen = HoverDeckGrip(grip.Marker, "拉响雾笛");
        int sounds = 0;
        void Count(Vector3 _) => sounds++;
        horn.HornSounded += Count;
        try
        {
            await CheckInterruptedHornGrip(grip, screen);
            Require(sounds == 0, "An interrupted reach must leave the horn quiet.");
            await CheckDeckGripApproach(grip, screen);
            await Ticks(45);
            Require(sounds == 1, $"One pull sounded the horn {sounds} times.");
            await CheckDeckGripReturn(grip, screen);
            Require(sounds == 1, "Letting go must leave the horn quiet.");
        }
        finally { horn.HornSounded -= Count; PanelMouse(screen, false); }
    }

    private Vector2 HoverDeckGrip(Marker3D grip, string action)
    {
        var position = grip.GetGlobalTransformInterpolated().Origin;
        Require(Player.Lens.IsPositionInFrustum(position), $"The {action} grip must be visible in the helm panel view.");
        var screen = HoverAt(position);
        Require(Player.HelmPanelPrompt.Contains(action), $"The {action} grip gives {Player.HelmPanelPrompt}.");
        Require(Player.InspectionCursor.Showing && Player.InspectionCursor.CurrentState == InspectionCursorState.Hover &&
            Player.InspectionCursor.CursorPosition.DistanceTo(screen) < 1f,
            $"Hovering {action} yielded cursor state {Player.InspectionCursor.CurrentState} at {Player.InspectionCursor.CursorPosition} vs {screen}.");
        return screen;
    }

    private async Task CheckDeckGripApproach(DeckGripProbe grip, Vector2 screen)
    {
        var home = await ObserveDeckGrip(grip, 1);
        PanelMouse(screen, true);
        var opening = await ObserveDeckGrip(grip, DeckGripOpenTicks);
        var travel = await ObserveDeckGrip(grip, DeckGripTravelTicks);
        var seated = await ObserveDeckGrip(grip, DeckGripSettleTicks);
        float openingTravel = opening.FingerSpan - home.FingerSpan;
        float closingTravel = travel.FingerSpan - seated.FingerSpan;
        GD.Print($"{grip.Hand} deck approach opened {openingTravel * 1000:F1} mm at {opening.HelmGap * 1000:F1} mm from the helm, " +
            $"cleared {travel.AftClearance * 1000:F1} mm, " +
            $"closed {closingTravel * 1000:F1} mm with {seated.DeckGap * 1000:F1} mm of palm drift.");
        Require(home.HelmGap < GripTolerance && openingTravel > DeckFingerTravelMeters &&
            opening.HelmGap < DeckOpenPalmGapMeters, "The glove must open before leaving the helm grip.");
        Require(travel.AftClearance > DeckClearanceMeters, "The moving glove must arc clear of the controls.");
        Require(seated.DeckGap < GripTolerance && closingTravel > DeckFingerTravelMeters,
            "The glove must close at the live deck grip.");
    }

    private async Task CheckDeckGripReturn(DeckGripProbe grip, Vector2 screen)
    {
        var held = await ObserveDeckGrip(grip, 6);
        PanelMouse(screen, false);
        var opening = await ObserveDeckGrip(grip, DeckGripOpenTicks);
        var travel = await ObserveDeckGrip(grip, DeckGripTravelTicks);
        var home = await ObserveDeckGrip(grip, DeckGripSettleTicks);
        float openingTravel = opening.FingerSpan - held.FingerSpan;
        float closingTravel = travel.FingerSpan - home.FingerSpan;
        GD.Print($"{grip.Hand} deck return opened {openingTravel * 1000:F1} mm at {opening.DeckGap * 1000:F1} mm from the device, " +
            $"cleared {travel.AftClearance * 1000:F1} mm, " +
            $"closed {closingTravel * 1000:F1} mm with {home.HelmGap * 1000:F1} mm of palm drift.");
        Require(held.DeckGap < GripTolerance && openingTravel > DeckFingerTravelMeters &&
            opening.DeckGap < DeckOpenPalmGapMeters, "The glove must open before leaving the moving deck grip.");
        Require(travel.AftClearance > DeckClearanceMeters, "The glove must return along the clearance arc.");
        Require(home.HelmGap < GripTolerance && closingTravel > DeckFingerTravelMeters,
            "The glove must close again at its live helm grip.");
    }

    private async Task CheckInterruptedHornGrip(DeckGripProbe grip, Vector2 screen)
    {
        const float ReversalToleranceMeters = .040f;
        PanelMouse(screen, true);
        var reaching = await ObserveDeckGrip(grip, 11);
        PanelMouse(screen, false);
        await ObserveDeckGrip(grip, 2);
        PanelMouse(screen, true);
        var resumed = await ObserveDeckGrip(grip, 2);
        PanelMouse(screen, false);
        var home = await ObserveDeckGrip(grip, 34);
        Require(reaching.AftClearance > DeckClearanceMeters &&
            resumed.HullPalm.DistanceTo(reaching.HullPalm) < ReversalToleranceMeters,
            "Regrabbing during a return must reverse the same path at the hand's current position.");
        Require(home.HelmGap < GripTolerance, "An interrupted reach must return the left glove to the wheel.");
    }

    private async Task<DeckGripSample> ObserveDeckGrip(DeckGripProbe grip, int ticks)
    {
        await Ticks(ticks);
        await ToSignal(grip.Rig, Skeleton3D.SignalName.SkeletonUpdated);
        return grip.Read();
    }

    private readonly record struct DeckGripSample(float FingerSpan, float HelmGap, float DeckGap,
        float AftClearance, Vector3 HullPalm);

    private sealed class DeckGripProbe(SurveyBoat boat, Skeleton3D rig, KeeperHand hand, Marker3D marker)
    {
        private readonly int _wrist = KeeperBody.RequireBone(rig, hand == KeeperHand.Right ? "HandR" : "HandL");
        private readonly int _index = KeeperBody.RequireBone(rig, hand == KeeperHand.Right ? "Pad0R" : "Pad0L");
        internal KeeperHand Hand => hand;
        internal Marker3D Marker => marker;
        internal Skeleton3D Rig => rig;

        internal DeckGripSample Read()
        {
            var hull = boat.GetGlobalTransformInterpolated();
            var wrist = rig.GetBoneGlobalPose(_wrist);
            var index = rig.GetBoneGlobalPose(_index).Origin;
            var palm = rig.GetGlobalTransformInterpolated() * (wrist * KeeperArmSolver.SocketOffset(hand));
            var helm = boat.HelmContact(hand).WorldPalm.Origin;
            var deck = marker.GetGlobalTransformInterpolated().Origin;
            float clearance = (palm - helm).Slide(helm.DirectionTo(deck)).Dot(hull.Basis.Z);
            return new(wrist.Origin.DistanceTo(index), palm.DistanceTo(helm), palm.DistanceTo(deck),
                clearance, hull.AffineInverse() * palm);
        }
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
        SendButton(MouseButton.Left, true);
        SendButton(MouseButton.Right, true);
        try
        {
            PanelKey(true);
            Require(Player.ReadHelm().WheelTarget == null, "The panel must release the mouse wheel target.");
            SendRightTrigger(1);
            SendButton(MouseButton.Left, false);
            SendButton(MouseButton.Right, false);
            PanelKey(false);
            SendRightTrigger(0);
            SendButton(MouseButton.Left, true);
            Require(Player.ReadHelm().WheelTarget == Boat.WheelPosition, "Closing the panel must allow a new wheel grab.");
            SendButton(MouseButton.Left, false);
            SendButton(MouseButton.Right, true);
            Input.ActionPress(LookUp);
            await Ticks(12);
            Require(Player.ReadHelm().LeverTarget is > .1f, "The panel swallowed the mouse release and blocked a fresh throttle grip.");
        }
        finally
        {
            Input.ActionRelease(LookUp);
            SendButton(MouseButton.Left, false);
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
        await CheckSeatedPosture(false);
        PanelKey(true);
        Require(Player.UsingHelmPanel && !Boat.Panel.Powered, "Tab must open an unpowered dashboard.");
        CheckPanelThrottleCut();
        await CheckGripRelease();
        await CheckPhysicalPress();
        await CheckRowArc(HelmButton.Searchlight, HelmButton.Sounding);
        await CheckRowArc(HelmButton.Sounding, HelmButton.Searchlight);
        await CheckPanelInstrumentCommands();
        await CheckCancelledPress();
        await CheckPauseDuringPress();
        await CheckPanelKeepsView();
    }

    private async Task CheckPanelKeepsView()
    {
        const float LookOffsetDegrees = 9f;
        var (yaw, pitch) = (Player.VoyageYaw, Player.VoyagePitch);
        bool frozen = Boat.Freeze;
        // Keep the hull still so the horizon compensation cannot affect the comparison.
        Boat.Freeze = true;
        try
        {
            Player.TakeHelm(Boat.Seat, yaw - Mathf.DegToRad(LookOffsetDegrees), pitch);
            await Ticks(4);
            var panel = Boat.Panel.GlobalPosition;
            Require(Player.Lens.IsPositionInFrustum(panel) && Root.GetVisibleRect().HasPoint(Player.Lens.UnprojectPosition(panel)),
                "The offset view must still include the helm panel.");
            var before = Boat.GlobalBasis.Inverse() * Player.Lens.GlobalBasis;
            float fov = Player.Lens.Fov;
            PanelKey(true);
            Require(Player.InspectionCursor.Showing, "Opening the helm panel must show the shared custom cursor.");
            await CheckPanelViewStable(before, fov, open: true);
            PanelKey(false);
            Require(!Player.InspectionCursor.Showing, "Closing the helm panel must hide the shared custom cursor.");
            await CheckPanelViewStable(before, fov, open: false);
        }
        finally
        {
            PanelKey(false);
            Player.TakeHelm(Boat.Seat, yaw, pitch);
            Boat.Freeze = frozen;
        }
    }

    private async Task CheckPanelViewStable(Basis before, float fov, bool open)
    {
        const int ObservationTicks = 30;
        const float AngleToleranceDegrees = .01f;
        string stage = open ? "held" : "released";
        float peak = 0f;
        bool clearDistantView = true;
        var lens = Player.Lens;
        for (int tick = 0; tick < ObservationTicks; tick++)
        {
            await Ticks(1);
            Require(Player.UsingHelmPanel == open, $"The panel mode did not follow Tab {stage}.");
            var view = Boat.GlobalBasis.Inverse() * lens.GlobalBasis;
            float angle = Mathf.Max(before.Y.AngleTo(view.Y), before.Z.AngleTo(view.Z));
            peak = Mathf.Max(peak, Mathf.RadToDeg(angle));
            Require(Mathf.IsEqualApprox(lens.Fov, fov), $"The helm FOV changed with Tab {stage}.");
            var optics = lens.Attributes ?? lens.GetWorld3D().CameraAttributes;
            clearDistantView &= optics is CameraAttributesPractical { DofBlurFarEnabled: false };
        }
        Require(peak < AngleToleranceDegrees, $"Tab {stage} shifted the helm view by {peak:F4} degrees.");
        Require(clearDistantView, $"Tab {stage} blurred the distant view.");
        GD.Print($"Tab {stage}: peak helm view drift {peak:F4} degrees over {ObservationTicks} frames.");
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
        var soundingBounds = Root.GetVisibleRect();
        if (DisplayServer.GetName() != "headless")
            Require(soundingBounds.HasPoint(sounding), $"Sounding button {sounding} fell outside the 16:9 viewport {soundingBounds} without forced camera turn.");
        var expectedSounding = sounding.Clamp(soundingBounds.Position, soundingBounds.End);
        Require(Player.InspectionCursor.Showing && Player.InspectionCursor.CurrentState == InspectionCursorState.Hover &&
            Player.InspectionCursor.CursorPosition.DistanceTo(expectedSounding) < 1f,
            $"Hovering sounding yielded cursor state {Player.InspectionCursor.CurrentState} at {Player.InspectionCursor.CursorPosition} vs {expectedSounding}.");
        Require(Player.HelmPanelPrompt == "发出测深脉冲", "Disabling button hints must keep the active panel action.");
        ClickPanel(sounding);
        await Ticks(72);
        var prompt = Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").GetChildren().OfType<Label>().Single();
        Require(prompt.Text.Contains("水深"), "The echo sounder must report depth on the helm display.");
        Player.ShowButtonHints = true;
        var callsign = Boat.BearingReceiver.GetNode<Label3D>("Callsign");
        string before = callsign.Text;
        ClickPanel(await InspectRow(HelmButton.Bearing, "切换测向"));
        await Ticks(72);
        Require(callsign.Text != before, "The bearing key must retune the actual receiver.");
        ClickPanel(HoverButton(HelmButton.Bearing));
        await Ticks(72);
        await CheckPanelAnchorButton();
    }

    private async Task CheckPanelAnchorButton()
    {
        var icon = Boat.Panel.GetNode<Sprite3D>("Anchor/Cap/Icon");
        var lamp = Boat.Panel.GetNode<MeshInstance3D>("Anchor/Cap/Power");
        var anchor = Boat.GetNode<Node3D>("Deck/AnchorWindlass/Anchor");
        Require(icon.Hframes == 3 && icon.Vframes == 4 && icon.Frame == (int)HelmButton.Anchor,
            "The helm anchor key must use its dedicated icon frame.");
        Require(Boat.Mooring == BoatMooring.Anchored && Boat.Panel.AnchorState == HelmAnchorState.Lowered && lamp.Visible,
            "The helm anchor indicator must start lit while anchored.");
        float deployedHeight = anchor.Position.Y;
        var screen = await InspectRow(HelmButton.Anchor, "收起船锚");
        var bounds = Root.GetVisibleRect();
        if (DisplayServer.GetName() != "headless")
            Require(bounds.HasPoint(screen), $"Anchor button {screen} fell outside the 16:9 viewport {bounds} without forced camera turn.");
        var expectedCursor = screen.Clamp(bounds.Position, bounds.End);
        Require(Player.InspectionCursor.Showing && Player.InspectionCursor.CurrentState == InspectionCursorState.Hover &&
            Player.InspectionCursor.CursorPosition.DistanceTo(expectedCursor) < 1f,
            $"Hovering anchor yielded cursor state {Player.InspectionCursor.CurrentState} at {Player.InspectionCursor.CursorPosition} vs {expectedCursor}.");
        ClickPanel(screen);
        Require(Player.InspectionCursor.CurrentState == InspectionCursorState.Pressed,
            "Clicking a helm button must immediately switch the shared cursor to Pressed.");
        await WaitForAnchorState(HelmAnchorState.Raising);
        await Ticks(30);
        Require(Player.InspectionCursor.CurrentState == InspectionCursorState.Busy,
            $"Hovering a busy anchor key yielded cursor state {Player.InspectionCursor.CurrentState}.");
        Require(Player.HelmPanelPrompt.Contains("正在收锚") && !Player.HelmPanelPrompt.Contains("左键"),
            $"Busy anchor prompt was {Player.HelmPanelPrompt}.");
        ClickPanel(screen);
        await Ticks(10);
        Require(anchor.Position.Y > deployedHeight && Boat.Panel.AnchorState == HelmAnchorState.Raising,
            "Clicking anchor must haul the physical windlass and ignore duplicate presses while busy.");
        await WaitForAnchorState(HelmAnchorState.Raised);
        Require(Boat.Mooring == BoatMooring.Free && !lamp.Visible && Player.HelmPanelPrompt.Contains("放下船锚"),
            "Raising anchor from the helm must free the boat, extinguish its lamp, and switch its prompt.");
        ClickPanel(HoverButton(HelmButton.Anchor));
        await WaitForAnchorState(HelmAnchorState.Lowering);
        Require(Player.HelmPanelPrompt.Contains("正在放锚"), $"Lowering anchor prompt was {Player.HelmPanelPrompt}.");
        await WaitForAnchorState(HelmAnchorState.Lowered);
        Require(Boat.Mooring == BoatMooring.Anchored && lamp.Visible && Player.HelmPanelPrompt.Contains("收起船锚"),
            "Lowering anchor from the helm must re-anchor the boat and relight its lamp.");
    }

    private async Task WaitForAnchorState(HelmAnchorState expected)
    {
        for (int tick = 0; tick < 160; tick++)
        {
            if (Boat.Panel.AnchorState == expected) return;
            await Ticks(1);
        }
        throw new TimeoutException($"Helm anchor stayed {Boat.Panel.AnchorState} (mooring {Boat.Mooring}) waiting for {expected}.");
    }

    private async Task CheckGripRelease()
    {
        MovePanelPointer(Vector2.One);
        Require(Player.InspectionCursor.Showing && Player.InspectionCursor.CurrentState == InspectionCursorState.Idle,
            "Moving off helm buttons must return the shared cursor to Idle.");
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
        Require(Paused && menu.Visible && !Player.UsingHelmPanel && !Player.InspectionCursor.Showing && Boat.Panel.Powered && Mathf.IsEqualApprox(cap.Position.Z, rest),
            "Entering the pause menu must reset the moving cap and conceal the custom cursor.");
        TapPause();
        PanelKey(true);
        Require(!Player.UsingHelmPanel, "Inspection held across pause must wait for a release.");
        PanelKey(false);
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

    private async Task CheckSeatedPosture(bool pointing)
    {
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        await ToSignal(rig, Skeleton3D.SignalName.SkeletonUpdated);
        var hand = rig.GetBoneGlobalPose(rig.FindBone("HandR"));
        var elbow = rig.GetBoneGlobalPose(rig.FindBone("ForearmR")).Origin;
        float bend = Mathf.RadToDeg((hand.Origin - elbow).AngleTo(-hand.Basis.Z));
        GD.Print($"Helm {(pointing ? "hover" : "grip")} wrist deviation: {bend:F1} degrees.");
        Require(bend < (pointing ? 22f : 27f), "The wrist must continue the line of the working forearm.");
        Require(!pointing || elbow.Y < hand.Origin.Y - .075f, "The pressing elbow should hang below the hand.");
        if (pointing) CheckIndexCurve(rig, -hand.Basis.X.Normalized());
        CheckSeatedFootrest(rig);
    }

    private void CheckSeatedFootrest(Skeleton3D rig)
    {
        const float SoleContactTolerance = .014f;
        var footrest = Boat.GetNode<CollisionShape3D>("HelmFootrest");
        var extent = ((BoxShape3D)footrest.Shape).Size * .5f;
        var toFootrest = footrest.GetGlobalTransformInterpolated().AffineInverse() * rig.GetGlobalTransformInterpolated();
        foreach (string bone in new[] { "BootL", "BootR" })
        {
            int boot = rig.FindBone(bone);
            var sole = toFootrest * (rig.GetBoneGlobalPose(boot) * (Vector3.Down * rig.GetBoneGlobalRest(boot).Origin.Y));
            Require(Mathf.Abs(sole.Y - extent.Y) < SoleContactTolerance && Mathf.Abs(sole.X) < extent.X && Mathf.Abs(sole.Z) < extent.Z,
                $"The seated {bone} sole must rest on the helm footrest, got {sole} in footrest space.");
        }
    }

    private static void CheckIndexCurve(Skeleton3D rig, Vector3 hinge)
    {
        Vector3 Joint(string name) => rig.GetBoneGlobalPose(rig.FindBone(name)).Origin;
        var root = Joint("Digit0R");
        var middle = Joint("Middle0R");
        var tip = Joint("Tip0R");
        var pad = Joint("Pad0R");
        float pip = Mathf.RadToDeg((middle - root).SignedAngleTo(tip - middle, hinge));
        float dip = Mathf.RadToDeg((tip - middle).SignedAngleTo(pad - tip, hinge));
        Require(pip is > 0 and < 32 && dip is > 0 and < 25,
            $"The hovering index should form a single gentle curve through both knuckles ({pip:F1}, {dip:F1}).");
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
        await CheckSeatedPosture(true);
        Require(Player.HelmPanelPrompt.Contains(action), $"Row {key} at {screen} yielded {Player.HelmPanelPrompt}.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture-panel") >= 0)
        {
            Require(Input.MouseMode == Input.MouseModeEnum.ConfinedHidden && Player.InspectionCursor.Showing,
                "The panel must hide and confine the OS pointer and render the shared custom cursor.");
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
