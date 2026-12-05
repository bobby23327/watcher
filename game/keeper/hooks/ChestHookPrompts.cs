using Godot;
using System;

internal readonly record struct ChestHookCard(Vector2 Anchor, string Item, bool Targeted, float Progress);

// Per-hook world-anchored deep-sea ink cards: what hangs there, which hook the hands aim at, and reach progress.
public partial class ChestHookPrompts : CanvasLayer
{
    private const float CardWidth = 104, CardLift = 58, ProgressHeight = 4;
    private const int ItemFontSize = 15, OutlineSize = 3;
    private static readonly InkThemePalette Palette = InkThemePalette.Abyssal;
    private static readonly Color InkOutline = new(0.02f, 0.055f, 0.085f, 0.92f);

    private readonly PanelContainer[] _cards = new PanelContainer[ChestHooks.Count];
    private readonly Label[] _items = new Label[ChestHooks.Count];
    private readonly ProgressBar[] _progress = new ProgressBar[ChestHooks.Count];
    private readonly ChestHookCard[] _shown = new ChestHookCard[ChestHooks.Count];
    private InkModalController _focusInk;
    private StyleBoxFlat _resting, _targeted;
    private Control _row;
    private int _targetedIndex = -1;

    internal bool Showing => _row.Visible;
    internal ChestHookCard Shown(ChestHook hook) => _shown[(int)hook];

    public override void _Ready()
    {
        _resting = Frame(Palette.Border with { A = 0.45f }, Palette.SurfaceFill with { A = 0.72f }, leftBorder: 1);
        _targeted = Frame(Palette.BorderFocused, Palette.SurfaceHover with { A = 0.92f }, leftBorder: 3);

        _focusInk = new InkModalController { Name = "HookFocusInk" };
        AddChild(_focusInk);
        _focusInk.Configure(InkModalConfig.HudCard, null, animateContentOffset: false);

        _row = new Control
        {
            Name = "Hooks",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Theme = InkUiTheme.BaseTheme,
            Visible = false,
        };
        AddChild(_row);
        foreach (var hook in ChestHooks.All) BuildCard(hook);
    }

    internal void Present(ReadOnlySpan<ChestHookCard> cards, float opacity)
    {
        if (cards.Length != ChestHooks.Count) throw new ArgumentException($"Expected {ChestHooks.Count} hook cards.", nameof(cards));
        _row.Visible = true;
        float alpha = Mathf.Clamp(opacity, 0, 1);
        _row.Modulate = new Color(1, 1, 1, alpha);
        int targeted = -1;
        for (int i = 0; i < cards.Length; i++)
        {
            PresentCard(i, cards[i]);
            if (cards[i].Targeted) targeted = i;
        }
        UpdateFocusInk(targeted, alpha);
    }

    internal void Conceal()
    {
        _row.Visible = false;
        _targetedIndex = -1;
        _focusInk?.ResetImmediate();
    }

    internal void ApplyTextSize(UiPreferences preferences)
    {
        int size = preferences.ScaleFontSize(ItemFontSize);
        foreach (var item in _items) item.AddThemeFontSizeOverride("font_size", size);
        _focusInk?.SetAppearance(preferences.InkOpacity * 0.85f, !preferences.AnimateInterface, preferences.ReduceFlashes);
    }

    private void UpdateFocusInk(int targeted, float alpha)
    {
        if (targeted < 0 || alpha <= 0.05f)
        {
            if (_targetedIndex >= 0)
            {
                _targetedIndex = -1;
                _focusInk?.CloseModal();
            }
            return;
        }
        var card = _cards[targeted];
        if (_targetedIndex != targeted || !_focusInk.IsOpenOrOpening)
        {
            _targetedIndex = targeted;
            _focusInk.OpenModal(card, new InkOpenOptions(Theme: InkThemePreset.Abyssal));
        }
        else
        {
            _focusInk.Renderer.BindTarget(card);
        }
    }

    private void PresentCard(int index, in ChestHookCard card)
    {
        _shown[index] = card;
        var panel = _cards[index];
        if (_items[index].Text != card.Item) _items[index].Text = card.Item;
        panel.AddThemeStyleboxOverride("panel", card.Targeted ? _targeted : _resting);
        _items[index].AddThemeColorOverride("font_color", card.Targeted ? Colors.White : Palette.TextPrimary);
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
        stack.AddThemeConstantOverride("separation", 4);
        var item = new Label { Name = "Item", HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        item.AddThemeFontSizeOverride("font_size", ItemFontSize);
        item.AddThemeConstantOverride("outline_size", OutlineSize);
        item.AddThemeColorOverride("font_outline_color", InkOutline);
        item.AddThemeColorOverride("font_color", Palette.TextPrimary);
        var progress = new ProgressBar { Name = "Progress", MaxValue = 1, Step = 0, ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, ProgressHeight), MouseFilter = Control.MouseFilterEnum.Ignore };
        progress.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(Palette.Core, .55f) });
        progress.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = Palette.AccentBright });
        stack.AddChild(item);
        stack.AddChild(progress);
        panel.AddChild(stack);
        _row.AddChild(panel);
        (_cards[(int)hook], _items[(int)hook], _progress[(int)hook]) = (panel, item, progress);
    }

    private static StyleBoxFlat Frame(Color border, Color fill, int leftBorder)
    {
        var frame = new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = border,
            ContentMarginLeft = 10,
            ContentMarginRight = 10,
            ContentMarginTop = 5,
            ContentMarginBottom = 6,
            AntiAliasing = true,
        };
        frame.SetBorderWidthAll(1);
        frame.BorderWidthLeft = leftBorder;
        frame.SetCornerRadiusAll(4);
        return frame;
    }
}
