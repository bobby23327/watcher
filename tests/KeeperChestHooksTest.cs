using Godot;
using System;
using System.Threading.Tasks;

public partial class KeeperChestHooksTest : WatchStartupTest
{
    private const KeeperHand Left = KeeperHand.Left, Right = KeeperHand.Right;
    // The legacy chord script needs two empty hooks; the middle-left hook stands in for the old centre hook.
    private const ChestHook L = ChestHook.Left, M = ChestHook.MiddleLeft, R = ChestHook.Right;
    private KeeperHands Hands => Player.Hands;
    private Label Hint => Player.GetNode<Label>("HookPrompts/Hint");
    private ChestHookPrompts Prompts => Player.GetNode<ChestHookPrompts>("HookPrompts");
    private KeeperBody Body => Player.GetNode<KeeperBody>("Keeper");
    private HandheldItem _keys, _radio;
    private HurricaneLanternItem _lamp;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        TranslationServer.SetLocale("zh_CN");
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage calm weather.");
            Require(Station.Clock.SetHour(14) == Error.Ok && Station.Clock.SetRateMultiplier(0) == Error.Ok, "Cannot stage daylight.");
            if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0) Root.HdrOutputRequested = false;
            await Frames(18);
            _radio = Hands.GetHeld(Left);
            _lamp = (HurricaneLanternItem)Hands.GetHeld(Right);
            _keys = Hands.OnHook(L);
            Require(_radio != null && _lamp != null && _keys != null, "Missing initial gear.");
            CheckInitialLoadout();
            await CheckCarryAndWalk();
            await CheckHungSwing();
            await CheckInspection();
            await CheckCameraFraming();
            await CheckTransfers();
            await CheckStowedGear();
            await CheckPointerAndPause();
            await CheckGlance();
            await CheckPointAndClick();
            await CheckGamepad();
            await CheckHelmExclusion();
        }
        finally { await ClosePatrol(); }
        GD.Print("Chest hooks passed physical reach, ownership, chord priority, stow, PTT, lamp, helm, point-and-click, " +
            "gamepad, world prompt, gate rebound, hung swing and glance checks.");
        Quit();
    }

    private void CheckInitialLoadout()
    {
        Require(ChestHooks.Count == 4, $"Expected four chest hooks, found {ChestHooks.Count}.");
        Require(_keys.DisplayLabel == "钥匙环" && Hands.OnHook(ChestHook.MiddleLeft) is TelescopeItem &&
            Hands.OnHook(ChestHook.MiddleRight) is MarlinspikeItem && Hands.OnHook(R) is CompassItem,
            "Starting hooks must carry keys, telescope, marlinspike and compass.");
        var scope = (TelescopeItem)Hands.OnHook(ChestHook.MiddleLeft);
        Require(scope.Magnification == 1 && scope.DisplayLabel == "望远镜", "A hooked telescope must not magnify.");
        var compass = (CompassItem)Hands.OnHook(R);
        Require(compass.DisplayLabel == "指南针" && compass.Raise == 0f, "A hooked compass must not be raised.");
        foreach (var hook in new[] { ChestHook.MiddleLeft, ChestHook.MiddleRight, R })
            Hands.Unhook(hook).Free();
        Require(Hands.OnHook(ChestHook.MiddleLeft) == null && Hands.OnHook(ChestHook.MiddleRight) == null && Hands.OnHook(R) == null,
            "Unhook left an item behind.");
    }

    private async Task CheckInspection()
    {
        Button(Left, true, L, false);
        await WaitForTransmit(Left, "Normal left mouse must hold PTT.");
        KeyInput(Key.Tab, true);
        Require(Player.InspectingHooks && Hint.Visible && !_radio.IsUsing && Player.InspectionCursor.Showing,
            "Tab must open the chest hooks with the shared custom cursor and release PTT.");
        if (DisplayServer.GetName() != "headless")
            Require(Input.MouseMode == Input.MouseModeEnum.ConfinedHidden, "Tab did not switch to the custom cursor.");
        Button(Left, false, L);
        KeyInput(Key.Tab, false);
        await Frames(36);
        var forward = -Player.Lens.GlobalBasis.Z;
        await CheckHookGaze(forward);
        await CheckWorldPrompts(["钥匙环", "空", "空", "空"]);
        CheckHookVisibility();
        Button(Left, true, L);
        Button(Left, false, L);
        Require(Hands.OnHook(L) == _keys, "A fast tap committed an exchange.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0) await Capture("open");
        KeyInput(Key.Tab, false);
        await Frames(30);
        Require(!Hint.Visible && forward.Dot(-Player.Lens.GlobalBasis.Z) > .98f, "Look direction did not return.");
        Require(!Prompts.Showing && !Player.InspectionCursor.Showing, "Closing the hooks left world prompts or the custom cursor on screen.");
        if (DisplayServer.GetName() != "headless") Require(Input.MouseMode == Input.MouseModeEnum.Captured, "Tab release did not recapture the pointer.");
        Button(Left, true, L, false);
        await WaitForTransmit(Left, "PTT not restored.");
        Button(Left, false, L, false);
    }

    private async Task CheckHookGaze(Vector3 forward)
    {
        var eye = Player.ToLocal(Player.Lens.GlobalPosition);
        var skeleton = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int head = skeleton.FindBone("Head");
        var neckPivot = skeleton.GetBoneGlobalPose(head).Origin;
        KeyInput(Key.Tab, true);
        await Frames(30);
        Require(forward.Dot(-Player.Lens.GlobalBasis.Z) < .75f, "Alt never pitched down.");
        var shift = Player.ToLocal(Player.Lens.GlobalPosition) - eye;
        Require(new Vector2(shift.X, shift.Z).Length() < .003f, $"Looking at hooks moved the eye horizontally by {shift}.");
        Require(JointAngles("Head").X < -.54f, "The head bone did not nod with the view.");
        Require(Mathf.Abs(skeleton.GetBoneGlobalPose(head).Origin.Z - neckPivot.Z) < .012f,
            "The neck pivot lunged forward during chest inspection.");
    }

    private void CheckHookVisibility()
    {
        float previous = float.NegativeInfinity;
        foreach (var hook in Enum.GetValues<ChestHook>())
        {
            var screen = Screen(hook);
            Require(Root.GetVisibleRect().HasPoint(screen) && screen.X > previous, $"Hook {hook} offscreen or out of order: {screen}.");
            previous = screen.X;
        }
    }

    private async Task CheckCameraFraming()
    {
        var lens = Player.Lens;
        var forward = -lens.GlobalBasis.Z;
        var originalComfort = Player.Comfort;
        var comfort = originalComfort with { ReducedMotion = false };
        var authoredAttributes = lens.Attributes;
        Player.ApplyCameraComfort(comfort);
        var upward = forward.Slide(Vector3.Up).Normalized().Lerp(Vector3.Up, .67f).Normalized();
        await AimAt(lens.GlobalPosition + upward * 12f);
        await Frames(54);
        Require(lens.Fov >= comfort.VerticalFov + 2f && lens.Fov <= comfort.VerticalFov + 3.5f,
            $"Upward framing reached {lens.Fov}° from a {comfort.VerticalFov}° base.");
        await AimAt(lens.GlobalPosition + forward * 12f);
        KeyInput(Key.Tab, true);
        await Frames(54);
        Require(lens.Fov <= comfort.VerticalFov - 1.5f && lens.Fov >= comfort.VerticalFov - 2f,
            $"Chest framing reached {lens.Fov}° from a {comfort.VerticalFov}° base.");
        CheckChestFocus(lens);
        Player.ApplyCameraComfort(comfort with { ReducedMotion = true });
        await Frames(4);
        Require(Mathf.IsEqualApprox(lens.Fov, comfort.VerticalFov), "Camera stabilization did not undo chest framing.");
        Require(lens.Attributes == authoredAttributes, "Camera stabilization did not restore the original camera attributes.");
        KeyInput(Key.Tab, false);
        Player.ApplyCameraComfort(comfort);
        await Frames(54);
        Require(Mathf.Abs(lens.Fov - comfort.VerticalFov) < .05f, "Closing chest inspection left a framing offset.");
        Player.ApplyCameraComfort(originalComfort);
    }

    private void CheckChestFocus(Camera3D lens)
    {
        if (RenderingServer.GetRenderingDevice() == null) return;
        var worldAttributes = Station.Ocean.Atmosphere.CameraAttributes as CameraAttributesPractical;
        Require(worldAttributes is { DofBlurFarDistance: > 100f }, "Chest focus modified the shared world attributes.");
        Require(lens.Attributes is CameraAttributesPractical { DofBlurFarDistance: < 2f, DofBlurFarEnabled: true },
            "Chest inspection did not move the player's focus to the equipment.");
    }

    private async Task CheckTransfers()
    {
        KeyInput(Key.Tab, true);
        await Frames(30);
        bool lit = _lamp.Lit;
        await Reach(Left, L);
        Require(Player.InspectionCursor.Showing && Player.InspectionCursor.CurrentState == InspectionCursorState.Pressed &&
            Player.InspectionCursor.CurrentProgress > .5f,
            $"Reaching a chest hook yielded cursor state {Player.InspectionCursor.CurrentState}, progress {Player.InspectionCursor.CurrentProgress:F2}.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0) await Capture("exchange");
        Button(Left, false, L);
        Require(Hands.GetHeld(Left) == _keys && Hands.OnHook(L) == _radio && Hands.GetHeld(Right) == _lamp, "Full-hand exchange lost an item.");
        await Reach(Right, R);
        await Reach(Left, M);
        Button(Right, false, M);
        Require(Hands.OnHook(R) == null && Hands.GetHeld(Right) == _lamp, "Passive release changed the lantern.");
        Button(Left, false, M);
        Require(Hands.OnHook(M) == _keys && Hands.GetHeld(Left) == null, "Hang failed.");
        await Reach(Left, M);
        await Reach(Right, L);
        Button(Right, false, L);
        Button(Left, false, L);
        Require(Hands.OnHook(L) == _lamp && Hands.GetHeld(Right) == _radio && Hands.GetHeld(Left) == null, "Hand-off committed twice.");
        Require(_lamp.Lit == lit && !_radio.IsUsing, "Hook operation leaked into equipment use.");
        await CheckLanternRegrasp(lit);
        await Reach(Left, M);
        KeyInput(Key.Tab, false);
        Button(Left, false, M, false);
        Require(Hands.OnHook(M) == _keys, "Tab release committed a pending pickup.");
    }

    private async Task CheckLanternRegrasp(bool lit)
    {
        await Reach(Right, L);
        var hook = Hands.HookMount(L);
        var local = hook.ToLocal(_lamp.GlobalPosition);
        Button(Right, false, L);
        Require(Hands.GetHeld(Right) == _lamp && Hands.OnHook(L) == _radio, "The lamp exchange lost its item.");
        float drift = 0;
        for (int tick = 0; tick < 5; tick++)
        {
            await Frames(1);
            drift = Mathf.Max(drift, local.DistanceTo(hook.ToLocal(_lamp.GlobalPosition)));
        }
        Require(drift < .008f, $"The lantern left the hook before regrasp ({drift * 1000:F1} mm).");
        await Frames(36);
        var grip = _lamp.GlobalTransform * _lamp.Grip(Right);
        Require(grip.Origin.DistanceTo(Hands.PalmTransform(Right).Origin) < .003f && _lamp.Lit == lit,
            "Withdrawal lost the real lantern grip or flame state.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0) await Capture("lantern-regrasp");
        await Reach(Right, L);
        Button(Right, false, L);
        Require(Hands.OnHook(L) == _lamp && Hands.GetHeld(Right) == _radio, "Restoring the lantern hook lost gear.");
    }

    private async Task CheckStowedGear()
    {
        await Tap("keeper_stow_right");
        await Frames(85);
        Require(Hands.GetHeld(Right) == null && Hands.GetEquipped(Right) == _radio, "Radio quick-stow failed.");
        KeyInput(Key.Tab, true);
        await Frames(30);
        await Reach(Right, M);
        Button(Right, false, M);
        Require(Hands.OnHook(M) == null && Hands.GetHeld(Right) == _keys, "Pickup with a holstered radio failed.");
        await Reach(Right, R);
        Button(Right, false, R);
        KeyInput(Key.Tab, false);
        await Tap("keeper_stow_right");
        await Frames(85);
        Require(Hands.GetHeld(Right) == _radio && Hands.OnHook(R) == _keys, "Quick draw lost the previous radio.");
        Button(Right, true, R, false);
        await WaitForTransmit(Right, "Transferred radio cannot transmit.");
        Button(Right, false, R, false);
    }

    private async Task CheckHelmExclusion()
    {
        const Key rebound = Key.G;
        var original = ControlBindings.Capture();
        using var remapped = new ConfigFile();
        remapped.SetValue(ControlPreferences.Section, BindingSlot.ConfigKeyFor(ControlCatalog.Inspect, BindingDevice.KeyboardMouse),
            ControlBinding.Keyboard(rebound).Encode());
        ControlBindingRuntime.Apply(ControlBindings.Read(remapped));
        try
        {
            KeyInput(rebound, true);
            Require(Player.InspectingHooks && !Player.UsingHelmPanel, "The remapped key did not open the chest hooks on foot.");
            KeyInput(rebound, false);
            await TakeHelmWithInspectionHeld(rebound);
            await CheckHelmGaze();
            CheckHelmInspectionSources(rebound);
        }
        finally { ControlBindingRuntime.Apply(original); }
    }

    private async Task TakeHelmWithInspectionHeld(Key rebound)
    {
        const int DeckContactTicks = 6;
        var boat = Game.Voyage.Boat;
        var deck = boat.DeckExit.GlobalPosition;
        var aim = (boat.Seat.GlobalPosition - deck - Vector3.Up * SurveyWalker.EyeHeight).Normalized();
        Player.PlaceVoyager(deck, Mathf.Atan2(-aim.X, -aim.Z), Mathf.Asin(aim.Y), Vector3.Zero);
        await Frames(DeckContactTicks);
        await Tap(ControlCatalog.Interact);
        Require(Player.Piloting && Player.PresentingBoatTransfer, "Could not start taking the helm from the deck.");
        KeyInput(rebound, true);
        await FinishBoatTransfer();
        KeyInput(rebound, true, echo: true);
        Require(!Player.UsingHelmPanel && !Player.InspectingHooks, "A press during the seat transfer leaked into the helm.");
        KeyInput(rebound, false);
        await Frames(36);
    }

    private void CheckHelmInspectionSources(Key rebound)
    {
        KeyInput(Key.Tab, true);
        Require(!Player.UsingHelmPanel, "The old keyboard binding still opened the helm panel.");
        KeyInput(Key.Tab, false);
        KeyInput(rebound, true);
        Require(Player.UsingHelmPanel && !Hint.Visible && Player.HelmPanelPrompt.Contains("松开 G 返回"),
            "The remapped inspection did not open the dashboard and update its hint.");
        PadButton(JoyButton.Back, true, device: 2);
        KeyInput(rebound, false);
        Require(Player.UsingHelmPanel, "A keyboard release closed the dashboard while the gamepad still held inspection.");
        PadButton(JoyButton.Back, false, device: 2);
        Require(!Player.UsingHelmPanel && Hands.OnHook(L) == _lamp, "Dashboard changed the inventory.");
    }

    private async Task CheckPointerAndPause()
    {
        KeyInput(Key.Tab, true);
        await Frames(30);
        Button(Left, true, M);
        using var motion = new InputEventMouseMotion { Position = Screen(R) };
        Root.PushInput(motion, true);
        await Frames(50);
        Require(Hint.Text.Contains("松开 鼠标左键 取下钥匙环"), "Moving a held left mouse did not select the far right hook.");
        Button(Right, true, R);
        await Frames(50);
        Require(Hint.Text.Contains("右手") && Hint.Text.Contains("松开 鼠标右键 挂上对讲机，取下钥匙环"),
            "Last pressed right hand did not take over the pointer.");
        KeyInput(Key.Escape, true);
        Require(!Player.InspectingHooks && !Hint.Visible, "Pause left a pending chest interaction.");
        Button(Left, false, R, false);
        Button(Right, false, R, false);
        KeyInput(Key.Tab, false);
        KeyInput(Key.Escape, false);
        await AwaitPauseMenu();
        Require(Hands.OnHook(R) == _keys && Hands.GetHeld(Right) == _radio, "Pause accepted a same-batch release.");
        KeyInput(Key.Escape, true);
        KeyInput(Key.Escape, false);
        await Frames(15);
        Require(Hands.OnHook(R) == _keys && Hands.GetHeld(Right) == _radio, "Pausing committed a pending exchange.");
    }

    private async Task AwaitPauseMenu()
    {
        var menu = Game.GetNode<CanvasLayer>("PatrolBreak");
        for (int frame = 0; frame < 180 && !menu.Visible; frame++)
            await ToSignal(this, SignalName.ProcessFrame);
        Require(menu.Visible && Paused, "The pause frame never exposed the menu.");
    }

    private async Task CheckWorldPrompts(string[] expected)
    {
        Require(Prompts.Showing && expected.Length == ChestHooks.Count, "Inspection did not show the hook prompts.");
        int targeted = 0;
        float previous = float.NegativeInfinity;
        foreach (var hook in ChestHooks.All)
        {
            var card = Prompts.Shown(hook);
            Require(card.Item == expected[(int)hook] && card.Progress == 0, $"Hook {hook} prompt shows {card}.");
            Require(Root.GetVisibleRect().HasPoint(card.Anchor) && card.Anchor.X > previous, $"Hook {hook} prompt is off its hook: {card.Anchor}.");
            previous = card.Anchor.X;
            if (card.Targeted) targeted++;
        }
        Require(targeted <= 1 && Hint.Text == "按住 鼠标左键 / 鼠标右键 伸手", $"Idle hook prompt is wrong: {targeted} targeted, '{Hint.Text}'.");
        Player.ShowButtonHints = false;
        await Frames(2);
        Require(Hint.Text == "" && Prompts.Showing, $"Hidden button hints still read '{Hint.Text}'.");
        Player.ShowButtonHints = true;
        await Frames(2);
        Require(Hint.Text == "按住 鼠标左键 / 鼠标右键 伸手", "Button hints did not return.");
    }

    private async Task CheckHungSwing()
    {
        float peak = 0;
        foreach (var action in new[] { "survey_forward", "survey_back" })
        {
            Input.ActionPress(action);
            peak = Mathf.Max(peak, await WatchSwing(24));
            Input.ActionRelease(action);
            peak = Mathf.Max(peak, await WatchSwing(24));
        }
        // Staying under the cone limit proves the damping, not the hard stop, bounds the swing.
        Require(peak > .2f && peak < 10, $"Walking swung the hung keys {peak:F2} degrees.");
        int settle = 0;
        while (_keys.HookSwingDegrees > .5f && settle++ < 240) await WatchSwing(1);
        Require(_keys.HookSwingDegrees <= .5f, $"The hung keys never settled ({_keys.HookSwingDegrees:F2} degrees).");
        GD.Print($"Hung keys swung {peak:F2} degrees and settled in {settle} frames.");
    }

    private async Task<float> WatchSwing(int frames)
    {
        float peak = 0;
        for (int frame = 0; frame < frames; frame++)
        {
            await Frames(1);
            peak = Mathf.Max(peak, _keys.HookSwingDegrees);
            foreach (var hook in ChestHooks.All)
                Require(Mathf.Abs(Hands.WebbingSway(hook)) <= .0601f, $"Hook {hook} webbing swayed {Hands.WebbingSway(hook):F3} rad.");
        }
        return peak;
    }

    private async Task CheckGlance()
    {
        KeyInput(Key.Tab, true);
        await Frames(30);
        float left = await GlanceAt(L), right = await GlanceAt(R);
        Require(Mathf.Abs(left) > Mathf.DegToRad(1) && Mathf.Abs(right) > Mathf.DegToRad(1) && left * right < 0,
            $"The head did not glance toward the outer hooks: {Mathf.RadToDeg(left):F1} / {Mathf.RadToDeg(right):F1} degrees.");
        var outside = new Vector2(Root.GetVisibleRect().End.X + 100, Screen(R).Y);
        using var motion = new InputEventMouseMotion { Position = outside };
        Root.PushInput(motion, true);
        await Frames(60);
        Require(Player.InspectingHooks && !Prompts.Shown(R).Targeted, "The pointer did not leave the outer hook.");
        RequireGlanceRest();
        await GlanceAt(R);
        KeyInput(Key.Tab, false);
        await Frames(60);
        RequireGlanceRest();
        Require(Hands.OnHook(R) == _keys && Hands.GetHeld(Right) == _radio, "Glancing changed the inventory.");
    }

    private void RequireGlanceRest()
    {
        var rest = Body.LayerDelta(KeeperBodyLayerSlot.HookGlance);
        Require(rest.HeadAngles.Length() < Mathf.DegToRad(.25f) && rest.ChestAngles.Length() < Mathf.DegToRad(.1f),
            $"The hook glance did not fade: {rest}.");
    }

    // Returns the settled total yaw toward the hovered hook after bounding every frame on the way there.
    private async Task<float> GlanceAt(ChestHook hook)
    {
        using var motion = new InputEventMouseMotion { Position = Screen(hook) };
        Root.PushInput(motion, true);
        float yaw = 0;
        for (int frame = 0; frame < 40; frame++)
        {
            await Frames(1);
            var delta = Body.LayerDelta(KeeperBodyLayerSlot.HookGlance);
            yaw = delta.HeadAngles.Y + delta.ChestAngles.Y;
            Require(Mathf.Abs(yaw) <= KeeperHookGlanceLayer.MaxHeadYaw + 1e-4f &&
                Mathf.Abs(delta.HeadAngles.X) <= KeeperHookGlanceLayer.MaxHeadPitch + 1e-4f &&
                Mathf.Abs(delta.ChestAngles.Y) <= KeeperHookGlanceLayer.MaxHeadYaw * .25f + 1e-4f &&
                delta.PelvisOffset == Vector3.Zero, $"The {hook} glance left its bounds: {delta}.");
        }
        Require(Prompts.Shown(hook).Targeted, $"Hovering {hook} did not highlight its prompt.");
        return yaw;
    }

    private async Task CheckPointAndClick()
    {
        Player.HookControlMode = ChestHookControlMode.PointAndClick;
        KeyInput(Key.Tab, true);
        await Frames(30);
        Require(Hint.Text == "按 鼠标左键 / 鼠标右键 取放", $"Point-and-click hint reads '{Hint.Text}'.");
        await Click(Left, R, () => Hands.GetHeld(Left) == _keys && Hands.OnHook(R) == null, "take");
        await Click(Left, M, () => Hands.OnHook(M) == _keys && Hands.GetHeld(Left) == null, "hang");
        await Click(Right, L, () => Hands.GetHeld(Right) == _lamp && Hands.OnHook(L) == _radio, "exchange");
        var grip = _lamp.GlobalTransform * _lamp.Grip(Right);
        Require(grip.Origin.DistanceTo(Hands.PalmTransform(Right).Origin) < .003f, "Clicked exchange did not regrasp the lantern.");
        await Click(Right, L, () => Hands.GetHeld(Right) == _radio && Hands.OnHook(L) == _lamp, "exchange back");
        await CheckClickCancel();
        KeyInput(Key.Tab, false);
        await Frames(10);
        Player.HookControlMode = ChestHookControlMode.HoldToSelect;
    }

    private async Task CheckClickCancel()
    {
        Button(Left, true, M);
        Button(Left, false, M);
        await Frames(10);
        float progress = Prompts.Shown(M).Progress;
        Require(progress is > 0 and < 1 && Hint.Text.Contains("左手") && Hint.Text.Contains("正在取下钥匙环"),
            $"A click did not start the reach: {progress:F2}, '{Hint.Text}'.");
        Button(Left, true, M);
        Button(Left, false, M);
        await Frames(40);
        Require(Hands.OnHook(M) == _keys && Hands.GetHeld(Left) == null && Prompts.Shown(M).Progress == 0,
            "A second click did not cancel the reach.");
    }

    // One click must carry the operation through; the gate it opened must snap back, rebound a little and rest.
    private async Task Click(KeeperHand hand, ChestHook hook, Func<bool> done, string operation)
    {
        Button(hand, true, hook);
        Button(hand, false, hook);
        var gate = new GateTrace();
        for (int frame = 0; frame < 180 && !(done() && gate.Rested); frame++)
        {
            await Frames(1);
            gate.Observe(Hands.GateAngle(hook));
        }
        Require(done(), $"A single {hand} click did not finish the {operation} at {hook}.");
        Require(gate.Peak is > .05f and <= .70f && gate.Rebound is > 1e-3f and < .15f && gate.Rested,
            $"The {hook} gate did not rebound and settle after the {operation}: {gate}.");
        await Frames(30);
        Require(Hands.GateAngle(hook) == 0, $"The {hook} gate kept chattering after it rested: {Hands.GateAngle(hook):F4}.");
    }

    private sealed class GateTrace
    {
        public float Peak, Rebound, Last = -1;
        public bool Closed;
        public bool Rested => Closed && Rebound > 0 && Last == 0;

        public void Observe(float angle)
        {
            Peak = Mathf.Max(Peak, angle);
            if (Closed && angle > Last) Rebound = Mathf.Max(Rebound, angle);
            if (Peak > .05f && angle < .02f) Closed = true;
            Last = angle;
        }

        public override string ToString() => $"peak {Peak:F3}, rebound {Rebound:F3}, closed {Closed}, last {Last:F4}";
    }

    private async Task CheckGamepad()
    {
        await OpenInspectionAcrossSources();
        await CheckStickHysteresis();
        await PadReach(Left, -.25f, M, "松开 LT 取下钥匙环");
        ReleaseOverlappingUseSources();
        Require(Hands.GetHeld(Left) == _keys && Hands.OnHook(M) == null, "LT release did not take the keys.");
        await PadReach(Right, 1, R, "松开 RT 挂上对讲机");
        Trigger(Right, false);
        Require(Hands.OnHook(R) == _radio && Hands.GetHeld(Right) == null, "RT release did not hang the radio.");
        await Frames(30);
        await PadReach(Right, 1, R, "松开 RT 取下对讲机");
        Trigger(Right, false);
        await Frames(30);
        await PadReach(Left, -.25f, M, "松开 LT 挂上钥匙环");
        Trigger(Left, false);
        Require(Hands.GetHeld(Right) == _radio && Hands.OnHook(M) == _keys && Hands.GetHeld(Left) == null, "Gamepad hook round trip lost gear.");
        PadButton(JoyButton.Back, false, device: 2);
        await Frames(30);
        Require(!Player.InspectingHooks && !Prompts.Showing, "Releasing Back left the hooks open.");
    }

    private async Task OpenInspectionAcrossSources()
    {
        Trigger(Left, true, device: 1);
        KeyInput(Key.Tab, true);
        PadButton(JoyButton.Back, true, device: 2);
        KeyInput(Key.Tab, false);
        await Frames(30);
        Require(Player.InspectingHooks && Hint.Text == "用右摇杆选择挂钩 · 按住 LT / RT 伸手", $"Back did not retain the hooks: '{Hint.Text}'.");
        Stick(-.25f);
        SendTrigger(Left, .82f, device: 1);
        await Frames(54);
        Require(Prompts.Shown(M).Progress == 0f && Hands.OnHook(M) == _keys,
            "A changing trigger pressure supplied a hook press without first returning to neutral.");
        Trigger(Left, false, device: 1);
    }

    private void ReleaseOverlappingUseSources()
    {
        Trigger(Left, true, device: 1);
        Button(Left, true, M);
        Trigger(Left, false);
        Trigger(Left, false, device: 1);
        Require(Hands.OnHook(M) == _keys && Hands.GetHeld(Left) == null, "A controller release completed the active mouse reach.");
        Button(Left, false, M);
    }

    private async Task CheckStickHysteresis()
    {
        (float Across, ChestHook Expected)[] steps =
            [(-1, L), (-.25f, M), (.05f, M), (.25f, ChestHook.MiddleRight), (-.05f, ChestHook.MiddleRight), (1, R)];
        foreach (var (across, expected) in steps)
        {
            Stick(across);
            await Frames(2);
            Require(Prompts.Shown(expected).Targeted, $"Right stick across {across} did not select {expected}.");
        }
        Stick(0, 0);
        await Frames(2);
        Require(Prompts.Shown(R).Targeted, "A recentred stick dropped the selection.");
    }

    private async Task PadReach(KeeperHand hand, float across, ChestHook hook, string prompt)
    {
        Stick(across);
        await Frames(2);
        Trigger(hand, true);
        await Frames(54);
        float gap = Hands.PalmTransform(hand).Origin.DistanceTo(Hands.HookContact(hand, hook).WorldPalm.Origin);
        bool seated = Hands.Operation(hand, hook) == HookOperation.Take || gap <= .038f;
        Require(Hint.Text.Contains(prompt) && seated && Prompts.Shown(hook).Progress >= .999f,
            $"{hand} trigger reach at {hook}: '{Hint.Text}', palm gap {gap:F3} m.");
    }

    private void Stick(float across, float lean = 1)
    {
        float up = -Mathf.Sqrt(Mathf.Max(0, 1 - across * across));
        foreach (var (axis, value) in new[] { (JoyAxis.RightX, across * lean), (JoyAxis.RightY, up * lean) })
        {
            using var input = new InputEventJoypadMotion { Axis = axis, AxisValue = value };
            Root.PushInput(input, true);
        }
    }

    private void Trigger(KeeperHand hand, bool squeezed, int device = 0) => SendTrigger(hand, squeezed ? 1f : 0f, device);

    private void SendTrigger(KeeperHand hand, float pressure, int device)
    {
        using var input = new InputEventJoypadMotion { Axis = hand == Left ? JoyAxis.TriggerLeft : JoyAxis.TriggerRight,
            AxisValue = pressure, Device = device };
        Root.PushInput(input, true);
    }

    private void PadButton(JoyButton button, bool down, int device = 0)
    {
        using var input = new InputEventJoypadButton { ButtonIndex = button, Pressed = down, Device = device };
        Root.PushInput(input, true);
    }

    private async Task Reach(KeeperHand hand, ChestHook hook)
    {
        Button(hand, true, hook);
        await Frames(54);
        var target = Hands.HookContact(hand, hook).WorldPalm.Origin;
        float gap = Hands.PalmTransform(hand).Origin.DistanceTo(target);
        Require(Hint.Text.Contains("松开") && gap <= .038f, $"{hand}/{hook}: {Hint.Text}; actual palm gap {gap:F3} m.");
        var card = Prompts.Shown(hook);
        Require(card.Targeted && card.Progress >= .999f, $"The {hook} prompt did not track the reach: {card}.");
    }

    private Vector2 Screen(ChestHook hook) => Player.Lens.UnprojectPosition(Hands.HookMount(hook).GetGlobalTransformInterpolated().Origin);

    private void Button(KeeperHand hand, bool down, ChestHook hook, bool aimAtHook = true)
    {
        using var input = new InputEventMouseButton { ButtonIndex = hand == Left ? MouseButton.Left : MouseButton.Right,
            Pressed = down, Position = aimAtHook ? Screen(hook) : Root.GetVisibleRect().GetCenter() };
        Root.PushInput(input, true);
    }

    private void KeyInput(Key key, bool down, bool echo = false)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = down, Echo = echo };
        Root.PushInput(input, true);
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task WaitForTransmit(KeeperHand hand, string message)
    {
        // The radio button changes state once the hand reaches the mouth.
        for (int tick = 0; tick < 90 && !_radio.IsUsing; tick++) await Frames(1);
        Require(_radio.IsUsing && _radio.UsingHand == hand, message);
    }

    private async Task Capture(string name)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(Root);
        Require(image.SavePng($"res://.godot/chest-hooks-{name}.png") == Error.Ok, "Cannot save chest inspection.");
        await ToSignal(this, SignalName.ProcessFrame);
    }
}
