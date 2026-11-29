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
    private Label _cue;
    private double _remaining;
    private AcousticCaptionPriority _priority;

    public override void _Ready()
    {
        Layer = CaptionLayer;
        _placement = new CenterContainer { Name = "Placement", MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(_placement);
        _placement.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        _placement.GrowVertical = Control.GrowDirection.Begin;
        _placement.OffsetTop = -BottomInsetPixels;
        _placement.OffsetBottom = -BottomInsetPixels;
        var background = new PanelContainer { Name = "Caption", MouseFilter = Control.MouseFilterEnum.Ignore };
        background.AddThemeStyleboxOverride("panel", CaptionStyle());
        _placement.AddChild(background);
        _cue = new Label { Name = "Cue", HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
        _cue.AddThemeFontOverride("font", new SystemFont { FontNames = ["Microsoft YaHei UI", "Noto Sans CJK SC", "PingFang SC", "Arial"] });
        _cue.AddThemeFontSizeOverride("font_size", 19);
        background.AddChild(_cue);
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
    }

    internal void ShowCue(string text, Camera3D listener = null, Vector3? source = null, float seconds = 2.5f,
        AcousticCaptionPriority priority = AcousticCaptionPriority.Environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (!float.IsFinite(seconds) || seconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        if (source is { } position && (!position.IsFinite() || !IsInstanceValid(listener)))
            throw new ArgumentException("Directional captions need a finite position and a live listener.", nameof(source));
        if (!AudioPreferences.Current.Captions || (_remaining > 0 && priority < _priority)) return;
        var direction = source.HasValue ? Direction(listener, source.Value) : null;
        string caption = direction == null ? text : $"{direction} · {text}";
        if (_remaining > 0 && _priority == priority && _cue.Text == caption) return;
        _cue.Text = caption;
        _priority = priority;
        _remaining = seconds;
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
        _cue.CustomMinimumSize = new(Mathf.Min(CaptionWidthPixels, width * 0.75f), 0f);
    }

    private static StyleBoxFlat CaptionStyle() => new()
    {
        BgColor = new(0.035f, 0.064f, 0.075f, 0.92f),
        ContentMarginLeft = 12f, ContentMarginRight = 12f,
        ContentMarginTop = 6f, ContentMarginBottom = 6f,
        CornerRadiusTopLeft = 5, CornerRadiusTopRight = 5,
        CornerRadiusBottomLeft = 5, CornerRadiusBottomRight = 5,
    };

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
