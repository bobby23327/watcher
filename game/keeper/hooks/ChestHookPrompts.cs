using Godot;
using System;

internal readonly record struct ChestHookCard(Vector2 Anchor, string Item, bool Targeted, float Progress);

// Per-hook world-anchored cards: what hangs there, which hook the hands are aiming at, and how far the reach has come.
public partial class ChestHookPrompts : CanvasLayer
{
    private const float CardWidth = 96, CardLift = 58, ProgressHeight = 3;
    private const int ItemFontSize = 15, OutlineSize = 4;
    private static readonly Color Brass = new(.94f, .77f, .5f), Ink = new(.03f, .043f, .036f), Paper = new(.88f, .93f, .9f);
    private readonly PanelContainer[] _cards = new PanelContainer[ChestHooks.Count];
    private readonly Label[] _items = new Label[ChestHooks.Count];
    private readonly ProgressBar[] _progress = new ProgressBar[ChestHooks.Count];
    private readonly ChestHookCard[] _shown = new ChestHookCard[ChestHooks.Count];
    private StyleBoxFlat _resting, _targeted;
    private Control _row;

    internal bool Showing => _row.Visible;
    internal ChestHookCard Shown(ChestHook hook) => _shown[(int)hook];

    public override void _Ready()
    {
        _resting = Frame(new Color(Brass, 0), new Color(Ink, .34f));
        _targeted = Frame(Brass, new Color(Ink, .58f));
        _row = new Control { Name = "Hooks", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        AddChild(_row);
        foreach (var hook in ChestHooks.All) BuildCard(hook);
    }

    internal void Present(ReadOnlySpan<ChestHookCard> cards, float opacity)
    {
        if (cards.Length != ChestHooks.Count) throw new ArgumentException($"Expected {ChestHooks.Count} hook cards.", nameof(cards));
        _row.Visible = true;
        _row.Modulate = new Color(1, 1, 1, Mathf.Clamp(opacity, 0, 1));
        for (int i = 0; i < cards.Length; i++) PresentCard(i, cards[i]);
    }

    internal void Conceal() => _row.Visible = false;

    internal void ApplyTextSize(UiPreferences preferences)
    {
        int size = preferences.ScaleFontSize(ItemFontSize);
        foreach (var item in _items) item.AddThemeFontSizeOverride("font_size", size);
    }

    private void PresentCard(int index, in ChestHookCard card)
    {
        _shown[index] = card;
        var panel = _cards[index];
        if (_items[index].Text != card.Item) _items[index].Text = card.Item;
        panel.AddThemeStyleboxOverride("panel", card.Targeted ? _targeted : _resting);
        _progress[index].Value = card.Progress;
        _progress[index].Modulate = new Color(1, 1, 1, card.Progress > 0 ? 1 : 0);
        var size = panel.GetCombinedMinimumSize();
        float width = Mathf.Max(CardWidth, size.X);
        panel.Size = new Vector2(width, size.Y);
        panel.Position = card.Anchor - new Vector2(width * .5f, CardLift + size.Y);
    }

    private void BuildCard(ChestHook hook)
    {
        var panel = new PanelContainer { Name = hook.ToString(), MouseFilter = Control.MouseFilterEnum.Ignore };
        var stack = new VBoxContainer { Name = "Stack", MouseFilter = Control.MouseFilterEnum.Ignore };
        stack.AddThemeConstantOverride("separation", 3);
        var item = new Label { Name = "Item", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        item.AddThemeFontSizeOverride("font_size", ItemFontSize);
        item.AddThemeConstantOverride("outline_size", OutlineSize);
        item.AddThemeColorOverride("font_outline_color", Ink);
        item.AddThemeColorOverride("font_color", Paper);
        var progress = new ProgressBar { Name = "Progress", MaxValue = 1, Step = 0, ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, ProgressHeight), MouseFilter = Control.MouseFilterEnum.Ignore };
        progress.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(Paper, .18f) });
        progress.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = Brass });
        stack.AddChild(item);
        stack.AddChild(progress);
        panel.AddChild(stack);
        _row.AddChild(panel);
        (_cards[(int)hook], _items[(int)hook], _progress[(int)hook]) = (panel, item, progress);
    }

    private static StyleBoxFlat Frame(Color border, Color fill)
    {
        var frame = new StyleBoxFlat { BgColor = fill, BorderColor = border, ContentMarginLeft = 6, ContentMarginRight = 6,
            ContentMarginTop = 3, ContentMarginBottom = 4 };
        frame.SetBorderWidthAll(1);
        frame.SetCornerRadiusAll(2);
        return frame;
    }
}
