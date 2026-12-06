#nullable enable
using Godot;
using System;

internal sealed partial class ActionHintsHud : Control
{
    internal const float RestOpacity = 0.60f;
    internal const float FadeSeconds = 0.18f;

    private const float RightInset = 28f, BottomInset = 22f;
    private const float EdgeMargin = 20f;
    private const float RowGap = 4f, LabelKeyGap = 8f, MinKeyWidth = 22f;
    private const int ActionFontSize = 15, KeyFontSize = 13;
    private static readonly Color ActionTextColor = new(0.86f, 0.90f, 0.90f, 1f);
    private static readonly Color KeyTextColor = new(0.92f, 0.95f, 0.96f, 1f);
    private static readonly Color OutlineInk = new(0.015f, 0.035f, 0.055f, 0.94f);
    private static readonly Color ShadowInk = new(0f, 0.015f, 0.03f, 0.72f);
    private static readonly Color KeyFill = new(0.020f, 0.052f, 0.080f, 0.52f);
    private static readonly Color KeyBorder = new(0.58f, 0.76f, 0.84f, 0.42f);

    private readonly ActionHintEntry[] _entries = new ActionHintEntry[PatrolActionHintsBuilder.MaxEntries];
    private readonly ActionHintEntry[] _scratch = new ActionHintEntry[PatrolActionHintsBuilder.MaxEntries];
    private readonly Label[] _actionLabels = new Label[PatrolActionHintsBuilder.MaxEntries];
    private readonly Label[] _keyLabels = new Label[PatrolActionHintsBuilder.MaxEntries];

    private Control? _content;
    private LabelSettings _actionStyle = null!;
    private LabelSettings _keyStyle = null!;
    private PatrolActionContext _context;
    private BindingDevice _device;
    private int _entryCount;
    private int _scaledActionSize = ActionFontSize, _scaledKeySize = KeyFontSize;
    private float _textScale = UiPreferences.DefaultTextScale;
    private float _opacity, _targetOpacity;
    private bool _presenting, _showButtonHints = true, _animate = true;

    internal int VisibleRowCount => Visible ? _entryCount : 0;
    internal float VisualOpacity => _opacity;

    internal ActionHintEntry GetVisibleRow(int index)
    {
        if (index < 0 || index >= VisibleRowCount)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Action hint index is out of range.");
        return _entries[index];
    }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        LayoutDirection = LayoutDirectionEnum.Ltr;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildVisuals();
        Resized += LayoutContent;
        ThemeChanged += LayoutContent;
        Hide();
        SetProcess(false);
        RebuildRows();
    }

    internal void ApplyAppearance(UiPreferences preferences)
    {
        bool hintsChanged = _showButtonHints != preferences.ShowButtonHints;
        bool motionChanged = _animate != preferences.AnimateInterface;
        bool scaleChanged = _textScale != preferences.TextScale;
        _showButtonHints = preferences.ShowButtonHints;
        _animate = preferences.AnimateInterface;
        _textScale = preferences.TextScale;
        if (scaleChanged) ApplyFontSizes(preferences);
        if (hintsChanged) RebuildRows();
        else if (motionChanged && !_animate) SnapOpacity();
    }

    internal void SetPresenting(bool presenting)
    {
        if (_presenting == presenting) return;
        _presenting = presenting;
        if (!presenting)
        {
            HideImmediate();
            return;
        }
        RebuildRows();
    }

    internal void SetDevice(BindingDevice device)
    {
        if (_device == device) return;
        _device = device;
        RebuildRows();
    }

    internal void SetContext(PatrolActionContext context)
    {
        if (_context == context) return;
        _context = context;
        RebuildRows();
    }

    internal void Refresh() => RebuildRows();

    public override void _Process(double delta)
    {
        float next = Mathf.MoveToward(_opacity, _targetOpacity, (float)delta / FadeSeconds);
        ApplyOpacity(next);
        if (next == _targetOpacity) FinishTransition();
    }

    private void BuildVisuals()
    {
        _content = new Control { Name = "Hints", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_content);
        _actionStyle = MakeLabelStyle(InkUiTheme.CreateBodyFont(glyphSpacing: 0), _scaledActionSize, ActionTextColor);
        _keyStyle = MakeLabelStyle(InkUiTheme.CreateTelemetryFont(glyphSpacing: 0), _scaledKeySize, KeyTextColor);
        var emptyStyle = new StyleBoxEmpty();
        var keyBox = MakeKeyBox();
        for (int i = 0; i < PatrolActionHintsBuilder.MaxEntries; i++)
        {
            _actionLabels[i] = AddLabel(_content, $"Action{i + 1}", _actionStyle, emptyStyle, HorizontalAlignment.Right);
            _keyLabels[i] = AddLabel(_content, $"Key{i + 1}", _keyStyle, keyBox, HorizontalAlignment.Center);
        }
    }

    private static StyleBoxFlat MakeKeyBox()
    {
        var box = new StyleBoxFlat
        {
            BgColor = KeyFill,
            BorderColor = KeyBorder,
            ContentMarginLeft = 6f,
            ContentMarginRight = 6f,
            ContentMarginTop = 1f,
            ContentMarginBottom = 2f,
            AntiAliasing = true,
        };
        box.SetBorderWidthAll(1);
        box.SetCornerRadiusAll(3);
        return box;
    }

    private static LabelSettings MakeLabelStyle(FontVariation font, int size, Color color) => new()
    {
        Font = font,
        FontSize = size,
        FontColor = color,
        OutlineSize = 2,
        OutlineColor = OutlineInk,
        ShadowSize = 4,
        ShadowOffset = new Vector2(0f, 1f),
        ShadowColor = ShadowInk,
        LineSpacing = 0f,
    };

    private static Label AddLabel(Control parent, string name, LabelSettings settings, StyleBox style, HorizontalAlignment alignment)
    {
        var label = new Label
        {
            Name = name,
            LabelSettings = settings,
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Center,
            Visible = false,
        };
        label.AddThemeStyleboxOverride("normal", style);
        parent.AddChild(label);
        return label;
    }

    private void ApplyFontSizes(UiPreferences preferences)
    {
        int actionSize = preferences.ScaleFontSize(ActionFontSize);
        int keySize = preferences.ScaleFontSize(KeyFontSize);
        if (_scaledActionSize == actionSize && _scaledKeySize == keySize) return;
        _scaledActionSize = actionSize;
        _scaledKeySize = keySize;
        if (_content == null) return;
        _actionStyle.FontSize = actionSize;
        _keyStyle.FontSize = keySize;
        LayoutContent();
    }

    private void RebuildRows()
    {
        if (_content == null) return;
        int nextCount = _presenting && _showButtonHints
            ? PatrolActionHintsBuilder.Build(_context, _device, _scratch)
            : 0;
        if (nextCount == 0)
        {
            BeginFadeOut();
            return;
        }
        bool changed = nextCount != _entryCount || !EntriesMatch(nextCount);
        if (changed) ApplyEntries(nextCount);
        BeginFadeIn();
    }

    private bool EntriesMatch(int nextCount)
    {
        for (int i = 0; i < nextCount; i++)
            if (_entries[i] != _scratch[i]) return false;
        return true;
    }

    private void ApplyEntries(int nextCount)
    {
        _entryCount = nextCount;
        for (int i = 0; i < PatrolActionHintsBuilder.MaxEntries; i++)
        {
            bool shown = i < nextCount;
            if (shown)
            {
                _entries[i] = _scratch[i];
                _actionLabels[i].Text = _entries[i].Action;
                _keyLabels[i].Text = _entries[i].Key;
            }
            else
            {
                _entries[i] = default;
                _actionLabels[i].Text = string.Empty;
                _keyLabels[i].Text = string.Empty;
            }
            _actionLabels[i].Visible = shown;
            _keyLabels[i].Visible = shown;
        }
        LayoutContent();
    }

    private void BeginFadeIn()
    {
        _targetOpacity = RestOpacity;
        if (!Visible) Show();
        if (!_animate || _opacity == _targetOpacity) SnapOpacity();
        else SetProcess(true);
    }

    private void BeginFadeOut()
    {
        _targetOpacity = 0f;
        if (!Visible || !_animate || !_presenting)
        {
            HideImmediate();
            return;
        }
        SetProcess(true);
    }

    private void SnapOpacity()
    {
        ApplyOpacity(_targetOpacity);
        FinishTransition();
    }

    private void HideImmediate()
    {
        _targetOpacity = 0f;
        ApplyOpacity(0f);
        ClearRows();
        if (Visible) Hide();
        SetProcess(false);
    }

    private void FinishTransition()
    {
        SetProcess(false);
        if (_targetOpacity > 0f) return;
        ClearRows();
        if (Visible) Hide();
    }

    private void ClearRows()
    {
        if (_entryCount == 0) return;
        _entryCount = 0;
        for (int i = 0; i < PatrolActionHintsBuilder.MaxEntries; i++)
        {
            _entries[i] = default;
            _actionLabels[i].Visible = false;
            _keyLabels[i].Visible = false;
        }
    }

    private void ApplyOpacity(float opacity)
    {
        _opacity = opacity;
        if (_content != null) _content.Modulate = Colors.White with { A = opacity };
    }

    private void LayoutContent()
    {
        if (_content == null || _entryCount == 0) return;
        Vector2 viewport = Size.X > 1f && Size.Y > 1f ? Size : GetViewportRect().Size;
        if (viewport.X <= 1f || viewport.Y <= 1f) return;

        Span<Vector2> actionSizes = stackalloc Vector2[PatrolActionHintsBuilder.MaxEntries];
        Span<Vector2> keySizes = stackalloc Vector2[PatrolActionHintsBuilder.MaxEntries];
        Span<float> rowHeights = stackalloc float[PatrolActionHintsBuilder.MaxEntries];
        float minKey = Mathf.Ceil(MinKeyWidth * _textScale);
        float maxWidth = 0f, totalHeight = 0f;

        for (int i = 0; i < _entryCount; i++)
        {
            Vector2 a = CeilSize(_actionLabels[i].GetMinimumSize());
            Vector2 k = CeilSize(_keyLabels[i].GetMinimumSize());
            k.X = Mathf.Max(minKey, k.X);
            float h = Mathf.Max(a.Y, k.Y);
            actionSizes[i] = a;
            keySizes[i] = k;
            rowHeights[i] = h;
            maxWidth = Mathf.Max(maxWidth, a.X + LabelKeyGap + k.X);
            totalHeight += h + (i > 0 ? RowGap : 0f);
        }

        _content.Size = new Vector2(maxWidth, totalHeight);
        _content.Position = new Vector2(
            Mathf.Max(EdgeMargin, viewport.X - RightInset - maxWidth),
            Mathf.Max(EdgeMargin, viewport.Y - BottomInset - totalHeight));

        float y = 0f;
        for (int i = 0; i < _entryCount; i++)
        {
            Vector2 a = actionSizes[i], k = keySizes[i];
            float h = rowHeights[i];
            _keyLabels[i].Size = k;
            _keyLabels[i].Position = new Vector2(maxWidth - k.X, y + Mathf.Round((h - k.Y) * 0.5f));
            _actionLabels[i].Size = a;
            _actionLabels[i].Position = new Vector2(maxWidth - k.X - LabelKeyGap - a.X, y + Mathf.Round((h - a.Y) * 0.5f));
            y += h + RowGap;
        }
    }

    private static Vector2 CeilSize(Vector2 size) => new(Mathf.Ceil(size.X), Mathf.Ceil(size.Y));
}
