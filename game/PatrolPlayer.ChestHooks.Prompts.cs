using Godot;

public partial class PatrolPlayer
{
    private const float HookHintDrop = 26;
    private const int HookHintFontSize = 16;
    private ChestHookPrompts _hookPrompts;
    private bool _hookPadInput;
    private float _hookTextScale = UiPreferences.DefaultTextScale;
    private readonly ChestHookCard[] _hookCards = new ChestHookCard[ChestHooks.Count];
    private ChestHookPrompts HookPromptLayer => _hookPrompts ??= GetNode<ChestHookPrompts>("HookPrompts");

    internal void ApplyInterfaceTextSize(UiPreferences preferences)
    {
        _interfaceMotion = preferences.AnimateInterface;
        _inspectionCursor?.SetMotion(_interfaceMotion && !Comfort.ReducedMotion);
        if (_hookTextScale == preferences.TextScale) return;
        _hookTextScale = preferences.TextScale;
        _hookHint.AddThemeFontSizeOverride("font_size", preferences.ScaleFontSize(HookHintFontSize));
        HookPromptLayer.ApplyTextSize(preferences);
    }

    private void HideHookPrompts()
    {
        _hookHint.Visible = false;
        HookPromptLayer.Conceal();
        if (!UsingHelmPanel) _inspectionCursor?.Conceal();
    }

    private void UpdateHookPrompts()
    {
        var cards = _hookCards;
        var focus = ActiveHookTarget() ?? SelectedHook();
        foreach (var hook in ChestHooks.All)
            cards[(int)hook] = new(HookScreenPoint(hook), Hands.OnHook(hook)?.DisplayLabel ?? ControlText.Local("空", "Empty"), hook == focus, HookProgress(hook));
        HookPromptLayer.Present(cards, Mathf.SmoothStep(0, 1, _hookView));
        string text = HookHintText();
        if (_hookHint.Text != text) _hookHint.Text = text;
        PlaceHookHint(focus);
        PresentHookCursor(focus);
    }

    private void PresentHookCursor() => PresentHookCursor(ActiveHookTarget() ?? SelectedHook());

    private void PresentHookCursor(ChestHook? focus)
    {
        if (!InspectingHooks || _inspectionCursor == null) return;
        var position = _hookSelector == HookSelector.Stick
            ? (focus is { } stickHook ? HookScreenPoint(stickHook) : Lens.UnprojectPosition(HookFrame.Origin))
            : _hookCursor;
        bool regrasping = HookRegrasping(focus);
        float progress = !regrasping && focus is { } activeHook ? HookProgress(activeHook) : 0f;
        var state = regrasping ? InspectionCursorState.Busy
            : _hookHand != null || progress > 0f ? InspectionCursorState.Pressed
            : focus.HasValue ? InspectionCursorState.Hover : InspectionCursorState.Idle;
        _inspectionCursor.Present(new(position, state, progress));
    }

    private bool HookRegrasping(ChestHook? focus)
    {
        if (_hookHand is { } hand && ReachOf(hand).Phase == HookPhase.Regrasping) return true;
        if (focus is not { } hook) return false;
        foreach (var reach in _reaches)
            if (reach.Target == hook && reach.Phase == HookPhase.Regrasping) return true;
        return false;
    }

    private float HookProgress(ChestHook hook)
    {
        float progress = 0;
        foreach (var reach in _reaches)
            if (reach.Target == hook && reach.Phase is HookPhase.Reaching or HookPhase.Regrasping)
                progress = Mathf.Max(progress, reach.Phase == HookPhase.Regrasping ? 1 : reach.Time);
        return progress;
    }

    // The action caption hangs under the focused hook so the eye stays on the hardware rather than the screen edge.
    private void PlaceHookHint(ChestHook? focus)
    {
        var anchor = focus is { } hook ? HookScreenPoint(hook) : Lens.UnprojectPosition(HookFrame.Origin);
        var size = _hookHint.GetCombinedMinimumSize();
        _hookHint.Size = size;
        _hookHint.Position = anchor + new Vector2(-size.X * .5f, HookHintDrop);
    }

    private string HookHintText()
    {
        if (_hookHand is { } hand)
        {
            string name = hand == KeeperHand.Left ? ControlText.Local("左手", "Left hand") : ControlText.Local("右手", "Right hand");
            return $"{name} · {HookPrompt(hand, ReachOf(hand))}";
        }
        if (!ShowButtonHints) return "";
        string keys = $"{ControlPrompt.For(ControlCatalog.UseLeft, HookDevice)} / {ControlPrompt.For(ControlCatalog.UseRight, HookDevice)}";
        string reach = _hookControlMode == ChestHookControlMode.PointAndClick
            ? ControlText.Local($"按 {keys} 取放", $"Press {keys} to transfer")
            : ControlText.Local($"按住 {keys} 伸手", $"Hold {keys} to reach");
        return _hookPadInput ? $"{SelectHookHint} · {reach}" : reach;
    }

    private string HookPrompt(KeeperHand hand, HookReach reach)
    {
        if (reach.Phase == HookPhase.Regrasping) return ControlText.Local("正在取下装备", "Taking the item off the hook");
        if (reach.Phase != HookPhase.Reaching || reach.Target is not { } hook)
            return ShowButtonHints ? SelectHookHint : ControlText.Local("选择挂钩", "Select a hook");
        string held = Hands.GetHeld(hand)?.DisplayLabel, hung = Hands.OnHook(hook)?.DisplayLabel;
        string prefix = HookActionPrefix(hand, reach);
        return Hands.Operation(hand, hook) switch
        {
            HookOperation.Take => prefix + ControlText.Local($"取下{hung}", $"take {hung}"),
            HookOperation.Hang => prefix + ControlText.Local($"挂上{held}", $"hang {held}"),
            HookOperation.Exchange => prefix + ControlText.Local($"挂上{held}，取下{hung}", $"hang {held} and take {hung}"),
            HookOperation.Empty => ControlText.Local("空钩", "Empty hook"),
            HookOperation.NoFit => ControlText.Local("装备与挂点或手位不匹配", "Item does not fit this hook or hand"),
            _ => ControlText.Local("等待手部就位", "Waiting for hand"),
        };
    }

    private BindingDevice HookDevice => _hookPadInput ? BindingDevice.Gamepad : BindingDevice.KeyboardMouse;

    private string SelectHookHint => _hookPadInput ? ControlText.Local("用右摇杆选择挂钩", "Select a hook with the right stick")
        : ControlText.Local("左右移动选择挂钩", "Move left or right to select a hook");

    private string HookActionPrefix(KeeperHand hand, HookReach reach)
    {
        if (reach.Latch != null) return ControlText.Local("正在", "Reaching to ");
        if (!HookReady(hand, reach)) return ControlText.Local("准备", "Ready to ");
        if (!ShowButtonHints) return "";
        string action = hand == KeeperHand.Left ? ControlCatalog.UseLeft : ControlCatalog.UseRight;
        string binding = _handInput.HookUseSources(hand) switch
        {
            (true, true) => $"{ControlPrompt.For(action, BindingDevice.KeyboardMouse)} + {ControlPrompt.For(action, BindingDevice.Gamepad)}",
            (true, false) => ControlPrompt.For(action, BindingDevice.KeyboardMouse),
            (false, true) => ControlPrompt.For(action, BindingDevice.Gamepad),
            _ => ControlPrompt.For(action, HookDevice),
        };
        return ControlText.Local($"松开 {binding} ", $"Release {binding} to ");
    }
}
