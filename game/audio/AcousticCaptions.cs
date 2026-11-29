using Godot;
using System;

internal enum AcousticCaptionPriority { Environment, Interaction, Dialogue }

public partial class AcousticCaptions : CanvasLayer
{
    private const int CaptionLayer = 4;
    private const float BottomInsetPixels = 76f;
    private const float CaptionWidthPixels = 480f;
    private const float MinimumDirectionDistance = 0.25f;
    private static readonly string[] Directions = ["前方", "右前方", "右侧", "右后方", "后方", "左后方", "左侧", "左前方"];

    private CenterContainer _placement;
    private PanelContainer _background;
    private ShaderMaterial _ink;
    private Label _cue;
    private double _remaining;
    private AcousticCaptionPriority _priority;
    private bool _presenting = true, _motion;

    public override void _Ready()
    {
        Layer = CaptionLayer;
        _placement = new CenterContainer { Name = "Placement", MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(_placement);
        _placement.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        _placement.GrowVertical = Control.GrowDirection.Begin;
        _placement.OffsetTop = -BottomInsetPixels;
        _placement.OffsetBottom = -BottomInsetPixels;
        _background = new PanelContainer { Name = "Caption", MouseFilter = Control.MouseFilterEnum.Ignore };
        _background.AddThemeStyleboxOverride("panel", new StyleBoxEmpty
        {
            ContentMarginLeft = 24, ContentMarginRight = 24, ContentMarginTop = 9, ContentMarginBottom = 9,
        });
        _placement.AddChild(_background);
        _cue = new Label { Name = "Cue", HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
        _cue.AddThemeFontSizeOverride("font_size", 19);
        _background.AddChild(_cue);
        ResizeCue();
        GetViewport().SizeChanged += ResizeCue;
        AudioPreferences.Changed += UpdatePreferences;
        HideCue();
    }

    public override void _ExitTree()
    {
        AudioPreferences.Changed -= UpdatePreferences;
        if (IsInstanceValid(_cue)) GetViewport().SizeChanged -= ResizeCue;
    }

    public override void _Process(double delta)
    {
        _remaining -= delta;
        if (_remaining <= 0) HideCue();
        else if (_motion && _ink != null) _ink.SetShaderParameter("reveal_progress", (float)Math.Min(1, _remaining / 0.25));
    }

    internal void ShowCue(string text, Camera3D listener = null, Vector3? source = null, float seconds = 2.5f,
        AcousticCaptionPriority priority = AcousticCaptionPriority.Environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!float.IsFinite(seconds) || seconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        if (source is { } position && (!position.IsFinite() || !IsInstanceValid(listener)))
            throw new ArgumentException("Directional captions need a finite position and a live listener.", nameof(source));
        if (!_presenting || !AudioPreferences.Current.Captions || (_remaining > 0 && priority < _priority)) return;
        var direction = source.HasValue ? Direction(listener, source.Value) : null;
        string caption = direction == null ? text : $"{direction} · {text}";
        if (_remaining > 0 && _priority == priority && _cue.Text == caption) return;
        _cue.Text = caption;
        _priority = priority;
        _remaining = seconds;
        ResizeCue();
        _ink?.SetShaderParameter("reveal_progress", 1f);
        _placement.Show();
        SetProcess(true);
    }

    private static string Direction(Camera3D listener, Vector3 source)
    {
        var listenerPose = listener.GlobalTransform;
        var difference = source - listenerPose.Origin;
        float right = difference.Dot(listenerPose.Basis.X.Normalized());
        float forward = difference.Dot(-listenerPose.Basis.Z.Normalized());
        if (new Vector2(right, forward).LengthSquared() < MinimumDirectionDistance * MinimumDirectionDistance) return null;
        int sector = Mathf.RoundToInt(Mathf.Atan2(right, forward) / (Mathf.Tau / Directions.Length));
        return Directions[(sector + Directions.Length) % Directions.Length];
    }

    private void ResizeCue()
    {
        float width = GetViewport().GetVisibleRect().Size.X;
        float textWidth = _cue.GetThemeFont("font").GetStringSize(_cue.Text, fontSize: _cue.GetThemeFontSize("font_size")).X;
        _cue.CustomMinimumSize = new(Mathf.Ceil(Mathf.Min(textWidth, Mathf.Min(CaptionWidthPixels, width * 0.75f))), 0f);
    }

    internal void UseSeaInk(Theme theme, ShaderMaterial template)
    {
        _placement.Theme = theme;
        _ink = (ShaderMaterial)template.Duplicate();
        var surface = SeaInkAssets.Surface(_ink);
        surface.ZIndex = -1;
        _background.AddChild(surface);
        surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    internal void ApplyAppearance(bool motion, float opacity)
    {
        _motion = motion;
        _ink.SetShaderParameter("ink_opacity", opacity);
        if (!motion) _ink.SetShaderParameter("reveal_progress", 1f);
    }

    internal void SetPresenting(bool presenting)
    {
        _presenting = presenting;
        Visible = presenting;
        SetProcess(presenting && _remaining > 0);
    }

    private void UpdatePreferences(AudioPreferences preferences)
    {
        if (!preferences.Captions) HideCue();
    }

    private void HideCue()
    {
        _remaining = 0;
        _placement.Hide();
        SetProcess(false);
    }
}
