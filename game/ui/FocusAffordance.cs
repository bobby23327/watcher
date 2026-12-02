using Godot;

internal partial class FocusAffordance : Control
{
    private const float GlyphPixels = 40f;
    private const float SpringFrequency = 26f;
    private const float SpringDamping = 0.83f;
    private const int HintFontSize = 16;
    private static readonly StringName Mark = "mark";
    private static readonly StringName PreviousMark = "previous_mark";
    private static readonly StringName Morph = "morph";
    private static readonly StringName Active = "active";
    private static readonly StringName Focus = "focus";
    private static readonly StringName Sag = "voltage_sag";
    private static readonly StringName Pixels = "size_pixels";
    private readonly ShaderMaterial _brass = new() { Shader = SeaInkAssets.Brass };
    private ColorRect _glyph;
    private Label _hint;
    private int _mark;
    private bool _motion;
    private float _morph = 1f, _velocity;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _glyph = SeaInkAssets.Surface(_brass);
        AddChild(_glyph);
        _glyph.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        _hint = new Label
        {
            MouseFilter = MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center,
            Modulate = new Color(1f, 1f, 1f, 0.64f),
        };
        _hint.AddThemeFontSizeOverride("font_size", HintFontSize);
        AddChild(_hint);
        _hint.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        _hint.OffsetLeft = -180;
        _hint.OffsetRight = 180;
        _hint.OffsetTop = 24;
        _hint.OffsetBottom = 48;
        GetViewport().SizeChanged += FitGlyph;
        FitGlyph();
        Clear();
    }

    public override void _ExitTree() => GetViewport().SizeChanged -= FitGlyph;

    private void FitGlyph()
    {
        var canvasScale = GetGlobalTransformWithCanvas().Scale * GetWindow().GetFinalTransform().Scale;
        var radius = Vector2.One * (GlyphPixels * 0.5f) / canvasScale;
        _glyph.OffsetLeft = -radius.X;
        _glyph.OffsetRight = radius.X;
        _glyph.OffsetTop = -radius.Y;
        _glyph.OffsetBottom = radius.Y;
        _brass.SetShaderParameter(Pixels, Vector2.One * GlyphPixels);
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
        _hint.Text = hint;
        _hint.Visible = hint.Length != 0;
        _brass.SetShaderParameter(Active, true);
        _brass.SetShaderParameter(Focus, engaged ? 1f : 0.45f);
        _brass.SetShaderParameter(Sag, _motion ? sag : 0f);
        if (mark == _mark) return;
        _brass.SetShaderParameter(PreviousMark, _mark);
        _brass.SetShaderParameter(Mark, mark);
        _mark = mark;
        _morph = _motion ? 0f : 1f;
        _velocity = 0f;
        _brass.SetShaderParameter(Morph, _morph);
        SetProcess(_motion);
    }

    internal void ApplySag(float sag) => _brass.SetShaderParameter(Sag, _motion ? sag : 0f);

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
        _brass.SetShaderParameter(Morph, Mathf.Clamp(_morph, 0f, 1f));
        if (Mathf.Abs(_morph - 1f) < 0.001f && Mathf.Abs(_velocity) < 0.01f) FinishMorph();
    }

    internal void Clear()
    {
        Hide();
        _mark = 0;
        _brass.SetShaderParameter(Mark, _mark);
        FinishMorph();
    }

    private void FinishMorph()
    {
        _morph = 1f;
        _velocity = 0f;
        _brass.SetShaderParameter(Morph, _morph);
        SetProcess(false);
    }
}
