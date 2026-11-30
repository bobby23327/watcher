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
    private HandheldItem _keys, _radio;
    private HurricaneLanternItem _lamp;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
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
            await CheckInspection();
            await CheckTransfers();
            await CheckStowedGear();
            await CheckPointerAndPause();
            await CheckHelmExclusion();
        }
        finally { await ClosePatrol(); }
        GD.Print("Chest hooks passed physical reach, ownership, chord priority, stow, PTT, lamp and helm checks.");
        Quit();
    }

    private void CheckInitialLoadout()
    {
        Require(ChestHooks.Count == 4, $"Expected four chest hooks, found {ChestHooks.Count}.");
        Require(_keys.DisplayLabel == "钥匙环" && Hands.OnHook(ChestHook.MiddleLeft) is TelescopeItem &&
            Hands.OnHook(ChestHook.MiddleRight) is MarlinspikeItem && Hands.OnHook(R) == null,
            "Starting hooks must carry keys, telescope, marlinspike and one empty hook.");
        var scope = (TelescopeItem)Hands.OnHook(ChestHook.MiddleLeft);
        Require(scope.Magnification == 1 && scope.DisplayLabel == "望远镜", "A hooked telescope must not magnify.");
        foreach (var hook in new[] { ChestHook.MiddleLeft, ChestHook.MiddleRight })
            Hands.Unhook(hook).Free();
        Require(Hands.OnHook(ChestHook.MiddleLeft) == null && Hands.OnHook(ChestHook.MiddleRight) == null, "Unhook left an item behind.");
    }

    private async Task CheckInspection()
    {
        var forward = -Player.Lens.GlobalBasis.Z;
        Button(Left, true, L, false);
        await WaitForTransmit(Left, "Normal left mouse must hold PTT.");
        KeyInput(Key.Alt, true);
        Require(Player.InspectingHooks && Hint.Visible && !_radio.IsUsing, "Alt must open and release PTT.");
        if (DisplayServer.GetName() != "headless") Require(Input.MouseMode == Input.MouseModeEnum.Visible, "Alt did not free the pointer.");
        Button(Left, false, L);
        await Frames(30);
        Require(forward.Dot(-Player.Lens.GlobalBasis.Z) < .75f, "Alt never pitched down.");
        float previous = float.NegativeInfinity;
        foreach (var hook in Enum.GetValues<ChestHook>())
        {
            var screen = Screen(hook);
            Require(Root.GetVisibleRect().HasPoint(screen) && screen.X > previous, $"Hook {hook} offscreen or out of order: {screen}.");
            previous = screen.X;
        }
        Button(Left, true, L);
        Button(Left, false, L);
        Require(Hands.OnHook(L) == _keys, "A fast tap committed an exchange.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0) await Capture("open");
        KeyInput(Key.Alt, false);
        await Frames(30);
        Require(!Hint.Visible && forward.Dot(-Player.Lens.GlobalBasis.Z) > .98f, "Look direction did not return.");
        if (DisplayServer.GetName() != "headless") Require(Input.MouseMode == Input.MouseModeEnum.Captured, "Alt release did not recapture the pointer.");
        Button(Left, true, L, false);
        await WaitForTransmit(Left, "PTT not restored.");
        Button(Left, false, L, false);
    }

    private async Task CheckTransfers()
    {
        KeyInput(Key.Alt, true);
        await Frames(30);
        bool lit = _lamp.Lit;
        await Reach(Left, L);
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
        KeyInput(Key.Alt, false);
        Button(Left, false, M, false);
        Require(Hands.OnHook(M) == _keys, "Alt release committed a pending pickup.");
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
        KeyInput(Key.Alt, true);
        await Frames(30);
        await Reach(Right, M);
        Button(Right, false, M);
        Require(Hands.OnHook(M) == null && Hands.GetHeld(Right) == _keys, "Pickup with a holstered radio failed.");
        await Reach(Right, R);
        Button(Right, false, R);
        KeyInput(Key.Alt, false);
        await Tap("keeper_stow_right");
        await Frames(85);
        Require(Hands.GetHeld(Right) == _radio && Hands.OnHook(R) == _keys, "Quick draw lost the previous radio.");
        Button(Right, true, R, false);
        await WaitForTransmit(Right, "Transferred radio cannot transmit.");
        Button(Right, false, R, false);
    }

    private async Task CheckHelmExclusion()
    {
        await Tap("patrol_interact");
        await Tap("patrol_interact");
        await FinishBoatTransfer();
        await Frames(36);
        Require(Player.Piloting, "Could not take the helm.");
        KeyInput(Key.Alt, true);
        Require(!Player.InspectingHooks, "Chest hooks stole helm controls.");
        KeyInput(Key.Space, true);
        Require(Player.UsingHelmPanel && !Hint.Visible, "Dashboard did not open.");
        KeyInput(Key.Alt, false);
        Require(Player.UsingHelmPanel, "Alt release closed dashboard.");
        KeyInput(Key.Space, false);
        Require(!Player.UsingHelmPanel && Hands.OnHook(L) == _lamp, "Dashboard changed the inventory.");
    }

    private async Task CheckPointerAndPause()
    {
        KeyInput(Key.Alt, true);
        await Frames(30);
        Button(Left, true, M);
        using var motion = new InputEventMouseMotion { Position = Screen(R), AltPressed = true };
        Root.PushInput(motion, true);
        await Frames(50);
        Require(Hint.Text.Contains("松键取下钥匙环"), "Moving a held left mouse did not select the far right hook.");
        Button(Right, true, R);
        await Frames(50);
        Require(Hint.Text.Contains("右手") && Hint.Text.Contains("松键挂上对讲机，取下钥匙环"),
            "Last pressed right hand did not take over the pointer.");
        KeyInput(Key.Escape, true);
        Require(!Player.InspectingHooks && !Hint.Visible, "Pause left a pending chest interaction.");
        Button(Left, false, R, false);
        Button(Right, false, R, false);
        KeyInput(Key.Alt, false);
        KeyInput(Key.Escape, false);
        KeyInput(Key.Escape, true);
        KeyInput(Key.Escape, false);
        await Frames(15);
        Require(Hands.OnHook(R) == _keys && Hands.GetHeld(Right) == _radio, "Pausing committed a pending exchange.");
    }

    private async Task Reach(KeeperHand hand, ChestHook hook)
    {
        Button(hand, true, hook);
        await Frames(54);
        var target = Hands.HookContact(hand, hook).WorldPalm.Origin;
        float gap = Hands.PalmTransform(hand).Origin.DistanceTo(target);
        Require(Hint.Text.Contains("松键") && gap <= .038f, $"{hand}/{hook}: {Hint.Text}; actual palm gap {gap:F3} m.");
    }

    private Vector2 Screen(ChestHook hook) => Player.Lens.UnprojectPosition(Hands.HookMount(hook).GetGlobalTransformInterpolated().Origin);

    private void Button(KeeperHand hand, bool down, ChestHook hook, bool alt = true)
    {
        using var input = new InputEventMouseButton { ButtonIndex = hand == Left ? MouseButton.Left : MouseButton.Right,
            Pressed = down, AltPressed = alt, Position = alt ? Screen(hook) : Root.GetVisibleRect().GetCenter() };
        Root.PushInput(input, true);
    }

    private void KeyInput(Key key, bool down)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = down, AltPressed = key == Key.Alt && down };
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
        using var image = Root.GetTexture().GetImage();
        Require(image.SavePng($"res://.godot/chest-hooks-{name}.png") == Error.Ok, "Cannot save chest inspection.");
        await ToSignal(this, SignalName.ProcessFrame);
    }
}
