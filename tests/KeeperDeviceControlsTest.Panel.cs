using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class KeeperDeviceControlsTest
{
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
        if (DisplayServer.GetName() != "headless") Root.WarpMouse(screen);
        using var motion = new InputEventMouseMotion { Position = screen };
        Root.PushInput(motion, true);
        return screen;
    }

    private void ClickPanel(Vector2 screen)
    {
        PressAt(screen, true);
        PressAt(screen, false);
    }

    private void PressAt(Vector2 screen, bool down)
    {
        using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = screen, Pressed = down };
        Root.PushInput(click, true);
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
            PressAt(screen, true);
            await Ticks(60);
            Require(held, "Holding the physical pump button must activate the pump.");
            PressAt(screen, false);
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
        PressAt(screen, true);
        await Ticks(36);
        CheckAnchor(KeeperHand.Right, lamp.AimGrip);
        using var drag = new InputEventMouseMotion { Position = screen, ScreenRelative = new(85, -30) };
        Root.PushInput(drag, true);
        Require(lamp.Aim.Length() > 0.05f, "Dragging the crank must turn the live searchlight.");
        PressAt(screen, false);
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
            PressAt(screen, true);
            await Ticks(90);
            CheckAnchor(KeeperHand.Left, lamp.HornGrip);
            Require(sounds == 1, $"One pull sounded the horn {sounds} times.");
        }
        finally { lamp.HornSounded -= Count; PressAt(screen, false); }
    }

    private async Task CheckHelmPanel()
    {
        await CheckThrottleTravel();
        PanelKey(true);
        Require(Player.UsingHelmPanel && !Boat.Panel.Powered, "Space must open an unpowered dashboard.");
        Input.ActionPress("survey_forward");
        try { Require(Player.ReadHelm().LeverRate > .9f, "The panel must leave forward lever control available."); }
        finally { Input.ActionRelease("survey_forward"); }
        Input.ActionPress("survey_back");
        try { Require(Player.ReadHelm().LeverRate < -.9f, "Panel operation must leave the pilot free to pull back the lever."); }
        finally { Input.ActionRelease("survey_back"); }
        await Ticks(24);
        await CheckPhysicalPress();
        await CheckRowArc(HelmButton.Searchlight, HelmButton.Sounding);
        await CheckRowArc(HelmButton.Sounding, HelmButton.Searchlight);
        ClickPanel(await InspectRow(HelmButton.Sounding, "测深"));
        await Ticks(72);
        var prompt = Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").GetChild<Label>(0);
        Require(prompt.Text.Contains("水深"), "The echo sounder must report depth on the helm display.");
        var callsign = Boat.BearingReceiver.GetNode<Label3D>("Callsign");
        string before = callsign.Text;
        ClickPanel(await InspectRow(HelmButton.Bearing, "切换测向"));
        await Ticks(72);
        Require(callsign.Text != before, "The bearing key must retune the actual receiver.");
        ClickPanel(HoverButton(HelmButton.Bearing));
        await Ticks(72);
        ClickPanel(HoverButton(HelmButton.Searchlight));
        PanelKey(false);
        await Ticks(54);
        Require(!Player.UsingHelmPanel && Boat.Panel.Powered, "Releasing Space must cancel a pending press.");
        var grip = Boat.GetNode<Marker3D>("Deck/Throttle/Travel/Grip");
        CheckAnchor(KeeperHand.Right, grip);
        await CaptureThrottleGrip(grip);
    }

    private async Task CheckThrottleTravel()
    {
        var grip = Boat.GetNode<Marker3D>("Deck/Throttle/Travel/Grip");
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int wrist = rig.FindBone("HandR");
        float drift = 0;
        void Observe()
        {
            var palm = rig.GetGlobalTransformInterpolated() * (rig.GetBoneGlobalPose(wrist) * KeeperArmSolver.SocketOffset(KeeperHand.Right));
            drift = Mathf.Max(drift, palm.DistanceTo(grip.GetGlobalTransformInterpolated().Origin));
        }
        rig.SkeletonUpdated += Observe;
        try
        {
            var neutral = Boat.ToLocal(grip.GlobalPosition);
            Require(Mathf.Abs(grip.GlobalBasis.Z.Dot(Boat.GlobalBasis.Y)) > .995f, "The neutral grip must be upright.");
            var ahead = await ThrottleAt("survey_forward", grip);
            var reverse = await ThrottleAt("survey_back", grip);
            Require(ahead.Z < neutral.Z - .08f && reverse.Z > neutral.Z + .08f, "The lever must push forward and pull aft.");
            var bottom = Boat.ToLocal(Boat.Panel.GetNode<Node3D>("Bearing").GlobalPosition);
            Require(ahead.Z > bottom.Z + .06f && neutral.Y < bottom.Y - .12f, "The lever sweep must clear the bottom button.");
            await Ticks(35);
        }
        finally { rig.SkeletonUpdated -= Observe; }
        GD.Print($"Throttle palm drift through full throw: {drift * 1000:F1} mm.");
        Require(drift < .008f, "The right glove must travel with the upright handle.");
    }

    private async Task CaptureThrottleGrip(Marker3D grip)
    {
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture-panel") < 0) return;
        float yaw = Player.VoyageYaw, pitch = Player.VoyagePitch;
        var focus = grip.GlobalPosition.Lerp(Boat.Panel.GlobalPosition, .36f);
        var aim = (focus - Player.Lens.GlobalPosition).Normalized();
        Player.TakeHelm(Boat.Seat, Mathf.Atan2(-aim.X,-aim.Z), Mathf.Asin(aim.Y));
        await Ticks(24);
        await CapturePanelView("throttle-grip");
        Player.TakeHelm(Boat.Seat, yaw, pitch);
        await Ticks(24);
    }

    private async Task<Vector3> ThrottleAt(string action, Marker3D grip)
    {
        Input.ActionPress(action);
        try { await Ticks(40); return Boat.ToLocal(grip.GlobalPosition); }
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
        int indexPad = rig.FindBone("Pad0R");
        float nearest = float.PositiveInfinity;
        void Measure()
        {
            var pad = rig.GetGlobalTransformInterpolated() * rig.GetBoneGlobalPose(indexPad).Origin;
            var face = cap.GetGlobalTransformInterpolated() * new Vector3(.022f,0,.010f);
            nearest = Mathf.Min(nearest, pad.DistanceTo(face));
        }
        rig.SkeletonUpdated += Measure;
        try { ClickPanel(screen); await Ticks(34); }
        finally { rig.SkeletonUpdated -= Measure; }
        GD.Print($"Helm panel index-to-key distance {1000*nearest:F1} mm.");
        Require(Boat.Panel.Powered && nearest < .016f && Player.HelmPanelPrompt.Contains("关闭远光灯"),
            "The physical fingertip must depress the key once and update its action.");
    }
}
