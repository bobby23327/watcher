using Godot;

/// <summary>
/// Frosted frozen-sea backdrop shown behind Pause, Settings, and Logbook.
/// Provides a cool, softly blurred stage so dark deep-sea ink tendrils and droplets stand out sharply.
/// </summary>
internal partial class PauseBackdrop : CanvasLayer
{
    private const int BackdropLayer = 2;
    private const float RevealSeconds = 0.26f;
    private const float RetreatSeconds = 0.24f;
    private static readonly StringName SharpFrame = "sharp_frame";
    private static readonly StringName MistFrame = "mist_frame";
    private static readonly StringName HasFrame = "has_frame";
    private static readonly StringName RevealProgress = "reveal_progress";
    private static readonly StringName ReadingMode = "reading_mode";
    private static readonly StringName MistLift = "mist_lift";

    private readonly ShaderMaterial _scene = new() { Shader = SeaInkAssets.Load<Shader>("res://game/ui/pause_scene.gdshader") };
    private ColorRect _sceneSurface;
    private ColorRect _fallbackSurface;
    private float _reveal;
    private bool _retreating;
    private bool _reading;

    internal bool NeedsTick => Visible && ((_retreating && _reveal > 0f) || (!_retreating && _reveal < 1f));

    public override void _Ready()
    {
        Layer = BackdropLayer;
        _sceneSurface = SeaInkAssets.Surface(_scene);
        _sceneSurface.Name = "FrozenScene";
        AddChild(_sceneSurface);
        _sceneSurface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _fallbackSurface = new ColorRect
        {
            Name = "FallbackMist",
            Color = new Color(0.11f, 0.19f, 0.24f, 1f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        AddChild(_fallbackSurface);
        _fallbackSurface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _scene.SetShaderParameter(HasFrame, false);
        _scene.SetShaderParameter(RevealProgress, 0f);
        _scene.SetShaderParameter(ReadingMode, 0f);
        _scene.SetShaderParameter(MistLift, 1f);
        Hide();
    }

    internal void Present(PauseFrame frame, bool motion, float opacity)
    {
        _retreating = false;
        bool hasFrame = frame != null;
        _sceneSurface.Visible = hasFrame;
        _fallbackSurface.Visible = !hasFrame;
        _scene.SetShaderParameter(HasFrame, hasFrame);
        if (hasFrame)
        {
            _scene.SetShaderParameter(SharpFrame, frame.Sharp);
            _scene.SetShaderParameter(MistFrame, frame.Mist);
        }
        else
        {
            _scene.SetShaderParameter(SharpFrame, default);
            _scene.SetShaderParameter(MistFrame, default);
        }
        _reveal = motion ? 0.12f : 1f;
        ApplyAppearance(motion, opacity);
        Show();
    }

    internal void ApplyAppearance(bool motion, float opacity)
    {
        if (!motion)
        {
            _reveal = _retreating ? 0f : 1f;
            if (_retreating) Hide();
        }
        float lift = Mathf.Clamp(Mathf.InverseLerp(0.75f, 1.5f, opacity) * 0.45f + 0.78f, 0.65f, 1.0f);
        _scene.SetShaderParameter(RevealProgress, _reveal);
        _scene.SetShaderParameter(MistLift, lift);
        if (_fallbackSurface != null) _fallbackSurface.Modulate = new Color(1f, 1f, 1f, _reveal);
    }

    internal void Advance(float seconds, Vector2 wind, float gale)
    {
        float duration = _retreating ? RetreatSeconds : RevealSeconds;
        _reveal = Mathf.MoveToward(_reveal, _retreating ? 0f : 1f, seconds / duration);
        _scene.SetShaderParameter(RevealProgress, _reveal);
        if (_fallbackSurface != null) _fallbackSurface.Modulate = new Color(1f, 1f, 1f, _reveal);
        if (_retreating && _reveal <= 0f) Hide();
    }

    internal void SetReading(bool reading)
    {
        if (_reading == reading) return;
        _reading = reading;
        _scene.SetShaderParameter(ReadingMode, reading ? 1f : 0f);
    }

    internal void Clear(bool retreat = false)
    {
        _retreating = retreat && _reveal > 0f;
        _sceneSurface.Visible = false;
        _fallbackSurface.Visible = _retreating;
        _scene.SetShaderParameter(HasFrame, false);
        _scene.SetShaderParameter(SharpFrame, default);
        _scene.SetShaderParameter(MistFrame, default);
        if (!_retreating) Hide();
    }
}
