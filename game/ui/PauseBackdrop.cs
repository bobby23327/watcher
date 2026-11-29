using Godot;

internal partial class PauseBackdrop : CanvasLayer
{
    private const int BackdropLayer = 2;
    private const int EdgeMist = 1, ReadingMist = 3;
    private const float ErosionSeconds = 0.34f;
    private static readonly StringName Form = "form";
    private static readonly StringName SharpFrame = "sharp_frame";
    private static readonly StringName MistFrame = "mist_frame";
    private static readonly StringName RevealProgress = "reveal_progress";
    private static readonly StringName Phase = "phase";
    private static readonly StringName Direction = "flow_direction";
    private static readonly StringName InkOpacity = "ink_opacity";
    private readonly ShaderMaterial _scene = new() { Shader = SeaInkAssets.Load<Shader>("res://game/ui/pause_scene.gdshader") };
    private readonly ShaderMaterial _curtain = (ShaderMaterial)SeaInkAssets.Ink.Duplicate();
    private ColorRect _sceneSurface;
    private Vector2 _phase;
    private float _reveal;
    private bool _retreating;
    private bool _reading;

    public override void _Ready()
    {
        Layer = BackdropLayer;
        _sceneSurface = AddSurface(_scene);
        _curtain.SetShaderParameter(Form, EdgeMist);
        AddSurface(_curtain);
        Hide();
    }

    private ColorRect AddSurface(ShaderMaterial material)
    {
        var surface = SeaInkAssets.Surface(material);
        AddChild(surface);
        surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return surface;
    }

    internal void Present(PauseFrame frame, bool motion, float opacity)
    {
        _phase = default;
        _retreating = false;
        _sceneSurface.Visible = frame != null;
        if (frame != null)
        {
            _scene.SetShaderParameter(SharpFrame, frame.Sharp);
            _scene.SetShaderParameter(MistFrame, frame.Mist);
        }
        _reveal = motion ? 0f : 1f;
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
        _curtain.SetShaderParameter(RevealProgress, _reveal);
        _curtain.SetShaderParameter(InkOpacity, opacity);
    }

    internal void Advance(float seconds, Vector2 wind, float gale)
    {
        _reveal = Mathf.MoveToward(_reveal, _retreating ? 0f : 1f, seconds / ErosionSeconds);
        if (_retreating && _reveal == 0f) Hide();
        _phase = (_phase + seconds * (new Vector2(0.011f, -0.008f) + wind * Mathf.Lerp(0.032f, 0.11f, gale)))
            .PosMod(1f);
        _curtain.SetShaderParameter(RevealProgress, _reveal);
        _curtain.SetShaderParameter(Direction, wind);
        _curtain.SetShaderParameter(Phase, _phase);
    }

    internal void SetReading(bool reading)
    {
        if (_reading == reading) return;
        _reading = reading;
        _curtain.SetShaderParameter(Form, reading ? ReadingMist : EdgeMist);
    }

    internal void Clear(bool retreat = false)
    {
        _retreating = retreat && _reveal > 0f;
        if (!_retreating) Hide();
        _sceneSurface.Hide();
        _scene.SetShaderParameter(SharpFrame, default);
        _scene.SetShaderParameter(MistFrame, default);
    }
}
