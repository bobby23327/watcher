using Godot;
using System;

public partial class PatrolPlayer
{
    private const float HookHintDrop = 26;
    private const int HookHintFontSize = 16;
    private ChestHookPrompts _hookPrompts;
    private bool _hookPadInput;
    private float _hookTextScale = UiPreferences.DefaultTextScale;
    private readonly ChestHookCard[] _hookCards = new ChestHookCard[ChestHooks.Count];
    // _Ready binds the Hint caption; the card layer is resolved on first use so the core player script stays untouched.
    private ChestHookPrompts HookPromptLayer => _hookPrompts ??= GetNode<ChestHookPrompts>("HookPrompts");

    internal void ApplyInterfaceTextSize(UiPreferences preferences)
    {
        if (_hookTextScale == preferences.TextScale) return;
        _hookTextScale = preferences.TextScale;
        _hookHint.AddThemeFontSizeOverride("font_size", preferences.ScaleFontSize(HookHintFontSize));
        HookPromptLayer.ApplyTextSize(preferences);
    }

    private void HideHookPrompts()
    {
        _hookHint.Visible = false;
        HookPromptLayer.Conceal();
    }

    private void UpdateHookPrompts()
    {
        var cards = _hookCards;
        var focus = ActiveHookTarget() ?? SelectedHook();
        foreach (var hook in ChestHooks.All)
            cards[(int)hook] = new(HookScreenPoint(hook), Hands.OnHook(hook)?.DisplayLabel ?? "空", hook == focus, HookProgress(hook));
        HookPromptLayer.Present(cards, Mathf.SmoothStep(0, 1, _hookView));
        string text = HookHintText();
        if (_hookHint.Text != text) _hookHint.Text = text;
        PlaceHookHint(focus);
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
        if (_hookHand is { } hand) return (hand == KeeperHand.Left ? "左手 · " : "右手 · ") + HookPrompt(hand, ReachOf(hand));
        if (!ShowButtonHints) return "";
        return (_hookPadInput, _hookControlMode) switch
        {
            (true, ChestHookControlMode.PointAndClick) => "右摇杆选择挂钩，按 LT / RT 让对应的手去取放",
            (true, _) => "右摇杆选择挂钩，按住 LT / RT 伸手",
            (false, ChestHookControlMode.PointAndClick) => "单击左键或右键让对应的手去取放",
            _ => "长按左键或右键伸手"
        };
    }

    private string HookPrompt(KeeperHand hand, HookReach reach)
    {
        if (reach.Phase == HookPhase.Regrasping) return "正在取下装备";
        if (reach.Phase != HookPhase.Reaching || reach.Target is not { } hook) return ShowButtonHints ? SelectHookHint : "选择挂钩";
        string held = Hands.GetHeld(hand)?.DisplayLabel, hung = Hands.OnHook(hook)?.DisplayLabel;
        string prefix = HookActionPrefix(hand, reach);
        return Hands.Operation(hand, hook) switch
        {
            HookOperation.Take => prefix + "取下" + hung,
            HookOperation.Hang => prefix + "挂上" + held,
            HookOperation.Exchange => $"{prefix}挂上{held}，取下{hung}",
            HookOperation.Empty => "空钩",
            HookOperation.NoFit => "装备与挂点或手位不匹配",
            _ => "等待手部就位"
        };
    }

    private string SelectHookHint => _hookPadInput ? "用右摇杆选择挂钩" : "左右移动选择挂钩";

    private string HookActionPrefix(KeeperHand hand, HookReach reach)
    {
        if (reach.Latch != null) return "正在";
        if (!HookReady(hand, reach)) return "准备";
        if (!ShowButtonHints) return "";
        return _hookPadInput ? "松扳机" : "松键";
    }
}
