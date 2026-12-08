using Godot;

/// <summary>
/// Crisp vector center focus affordance in the unified deep-sea palette.
/// Replaces the legacy etched_brass shader with lightweight anti-aliased Canvas drawing.
/// </summary>
internal partial class FocusAffordance : Control
{
    private const float GlyphRadius = 18f;
    private const float SpringFrequency = 26f;
    private const float SpringDamping = 0.83f;
    private const int HintFontSize = 16;
    private static readonly Color AbyssalOutline = new(0.02f, 0.055f, 0.085f, 0.92f);
    private static readonly Color FoamWhite = InkThemePalette.Abyssal.TextPrimary;
    private static readonly Color IceCyan = InkThemePalette.Abyssal.AccentBright;

    private Control _glyph;
    private Label _hint;
    private int _mark;
    private bool _engaged;
    private bool _motion;
    private float _morph = 1f, _velocity, _sag;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _glyph = new Control { Name = "Glyph", MouseFilter = MouseFilterEnum.Ignore };
        _glyph.Draw += DrawGlyph;
        AddChild(_glyph);
        _glyph.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        _hint = new Label
        {
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _hint.AddThemeFontSizeOverride("font_size", HintFontSize);
        _hint.AddThemeColorOverride("font_color", FoamWhite);
        _hint.AddThemeColorOverride("font_outline_color", AbyssalOutline);
        _hint.AddThemeConstantOverride("outline_size", 2);
        AddChild(_hint);
        _hint.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        _hint.OffsetLeft = -180;
        _hint.OffsetRight = 180;
        _hint.OffsetTop = 24;
        _hint.OffsetBottom = 50;
        Clear();
    }

    internal void SetMotion(bool motion)
    {
        _motion = motion;
        if (!motion) FinishMorph();
    }

    internal void ApplyTextSize(UiPreferences preferences) =>
        _hint.AddThemeFontSizeOverride("font_size", preferences.ScaleFontSize(HintFontSize));

    internal void Present(int mark, bool engaged, string hint, float sag)
    {
        Show();
        _engaged = engaged;
        _sag = _motion ? sag : 0f;
        _hint.Text = hint;
        _hint.Visible = hint.Length != 0;
        if (mark != _mark)
        {
            _mark = mark;
            _morph = _motion ? 0f : 1f;
            _velocity = 0f;
            SetProcess(_motion);
        }
        _glyph.QueueRedraw();
    }

    internal void ApplySag(float sag)
    {
        _sag = _motion ? sag : 0f;
        _glyph.QueueRedraw();
    }

    public override void _Process(double delta)
    {
        float elapsed = (float)delta;
        float decay = SpringDamping * SpringFrequency;
        float rate = SpringFrequency * Mathf.Sqrt(1f - SpringDamping * SpringDamping);
        float sine = Mathf.Sin(rate * elapsed), cosine = Mathf.Cos(rate * elapsed);
        float x = _morph - 1f, gradient = (_velocity + decay * x) / rate;
        float falloff = Mathf.Exp(-decay * elapsed);
        float phase = x * cosine + gradient * sine;
        _morph = 1f + falloff * phase;
        _velocity = falloff * (rate * (gradient * cosine - x * sine) - decay * phase);
        _glyph.QueueRedraw();
        if (Mathf.Abs(_morph - 1f) < 0.001f && Mathf.Abs(_velocity) < 0.01f) FinishMorph();
    }

    internal void Clear()
    {
        Hide();
        _mark = 0;
        _engaged = false;
        FinishMorph();
    }

    private void FinishMorph()
    {
        _morph = 1f;
        _velocity = 0f;
        SetProcess(false);
        _glyph?.QueueRedraw();
    }

    private void DrawGlyph()
    {
        float scale = Mathf.Lerp(0.76f, 1f, Mathf.Clamp(_morph, 0f, 1f));
        float sagDim = 1f - 0.55f * _sag;
        Color stroke = (_engaged ? IceCyan : FoamWhite) * sagDim;
        stroke.A = 0.96f;

        if (_mark == 1)
        {
            float r = 10f * scale;
            _glyph.DrawArc(Vector2.Zero, r, -Mathf.Pi * 0.8f, Mathf.Pi * 0.45f, 20, AbyssalOutline, 4.4f, antialiased: true);
            _glyph.DrawArc(Vector2.Zero, r, -Mathf.Pi * 0.8f, Mathf.Pi * 0.45f, 20, stroke, 2.0f, antialiased: true);
            DrawArrow(new Vector2(r * 0.16f, r * 0.98f), new Vector2(-1f, 0.25f).Normalized(), stroke);
        }
        else if (_mark == 2)
        {
            float h = 9.5f * scale;
            DrawStroke(new Vector2(0, h), new Vector2(0, -h), stroke);
            DrawStroke(new Vector2(-4.5f * scale, h), new Vector2(4.5f * scale, h), stroke);
            DrawArrow(new Vector2(0, -h), new Vector2(0, 1f), stroke);
        }
        else if (_mark == 3)
        {
            float w = 10.5f * scale;
            DrawStroke(new Vector2(-w, 0), new Vector2(w, 0), stroke);
            DrawArrow(new Vector2(-w, 0), new Vector2(1f, 0), stroke);
            DrawArrow(new Vector2(w, 0), new Vector2(-1f, 0), stroke);
        }
        else
        {
            float r = (_engaged ? 4.2f : 3.2f) * scale;
            _glyph.DrawCircle(Vector2.Zero, r + 1.8f, AbyssalOutline, antialiased: true);
            _glyph.DrawCircle(Vector2.Zero, r, stroke, antialiased: true);
        }
    }

    private void DrawStroke(Vector2 from, Vector2 to, Color color)
    {
        _glyph.DrawLine(from, to, AbyssalOutline, 4.4f, antialiased: true);
        _glyph.DrawLine(from, to, color, 2.0f, antialiased: true);
    }

    private void DrawArrow(Vector2 tip, Vector2 back, Color color)
    {
        Vector2 across = new(-back.Y, back.X);
        Vector2 foot = tip + back * 5.2f;
        DrawStroke(tip, foot + across * 3.8f, color);
        DrawStroke(tip, foot - across * 3.8f, color);
    }
}
