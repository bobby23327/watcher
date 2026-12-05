using Godot;

internal partial class NarrativeOverlay
{
    private const int CaptionFontSize = 24;
    private const int SpeakerFontSize = 17;
    private const int NoteFontSize = 22;
    private const float BottomInset = 105f;
    private const float MaximumTextWidth = 760f;
    private const float HorizontalPadding = 28f;
    private const float VerticalPadding = 16f;
    private const float SignalGap = 10f;
    private const float SignalLineGap = 6f;
    private static readonly Vector2 SignalSize = new(34f, 18f);
    private static readonly Vector2 ContentPadding = new(HorizontalPadding, VerticalPadding);
    private static readonly InkThemePalette Palette = InkThemePalette.Abyssal;

    private InkModalController _ink;
    private Control _message;
    private Control _backingFrame;
    private Control _signal;
    private Label _voice, _body;
    private Vector2 _bodyOrigin;

    private void BuildVisuals()
    {
        _ink = new InkModalController { Name = "CaptionInk" };
        AddChild(_ink);

        _backingFrame = new Control { Name = "BackingFrame", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_backingFrame);

        _message = new Control { Name = "Message", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_message);

        _signal = new Control { Name = "RadioSignal", MouseFilter = MouseFilterEnum.Ignore, Size = SignalSize };
        _signal.Draw += DrawSignalMeter;
        _message.AddChild(_signal);

        _voice = AddMessageLabel("Speaker", Palette.AccentBright);
        _voice.AddThemeFontSizeOverride("font_size", SpeakerFontSize);
        _body = AddMessageLabel("Text", Palette.TextPrimary);
    }

    private void ShowMessage()
    {
        bool radio = _shown == Content.Caption;
        _body.Text = radio ? _caption : _note;
        _body.AddThemeFontSizeOverride("font_size", radio ? _captionAppearance.ScaleFontSize(CaptionFontSize) : _noteFontSize);
        _signal.Visible = _voice.Visible = radio && _captionAppearance.ShowSpeaker;
        if (_voice.Visible)
        {
            _voice.Text = _speaker;
            _voice.AddThemeFontSizeOverride("font_size", _captionAppearance.ScaleFontSize(SpeakerFontSize));
            _signal.QueueRedraw();
        }
        Layout();
    }

    private void Layout()
    {
        if (_shown == Content.None) return;
        float widthLimit = Mathf.Clamp(Size.X - 2f * (HorizontalPadding + 40f), SignalSize.X + SignalGap + 1f, MaximumTextWidth);
        Vector2 bodySize = FitLabel(_body, widthLimit);
        Vector2 header = _voice.Visible ? LayoutSignal(widthLimit) : Vector2.Zero;
        float width = Mathf.Max(bodySize.X, header.X);
        float height = bodySize.Y + header.Y;
        _message.Size = new(width, height);
        _message.Position = new((Size.X - width) * 0.5f, Size.Y - BottomInset - height);
        _backingFrame.Position = _message.Position - ContentPadding;
        _backingFrame.Size = _message.Size + ContentPadding * 2f;
        _bodyOrigin = new((width - bodySize.X) * 0.5f, header.Y);
        if (_voice.Visible) CenterSignal(width, header.X);
        _ink.RefreshContentRestPosition();
        UpdateTextDrift();
    }

    private Vector2 LayoutSignal(float widthLimit)
    {
        var voiceSize = FitLabel(_voice, widthLimit - SignalGap - SignalSize.X);
        return new(voiceSize.X + SignalGap + SignalSize.X, Mathf.Max(voiceSize.Y, SignalSize.Y) + SignalLineGap);
    }

    private void CenterSignal(float width, float headerWidth)
    {
        float x = (width - headerWidth) * 0.5f;
        float center = Mathf.Max(_voice.Size.Y, SignalSize.Y) * 0.5f;
        _signal.Position = new(x, center - SignalSize.Y * 0.5f);
        _voice.Position = new(x + SignalSize.X + SignalGap, center - _voice.Size.Y * 0.5f);
    }

    private void DrawSignalMeter()
    {
        const int bars = 5;
        float gap = 3f;
        float barWidth = (SignalSize.X - gap * (bars - 1)) / bars;
        float sagDim = 1f - 0.55f * _voltageSag;
        for (int i = 0; i < bars; i++)
        {
            float frac = (i + 1) / (float)bars;
            float h = Mathf.Lerp(5f, SignalSize.Y - 2f, frac);
            bool lit = _integrity >= frac - 0.14f;
            Color color = lit ? Palette.AccentBright * sagDim : Palette.Border with { A = 0.35f };
            _signal.DrawRect(new Rect2(i * (barWidth + gap), SignalSize.Y - h, barWidth, h), color);
        }
    }

    private static Vector2 FitLabel(Label label, float widthLimit)
    {
        var font = label.GetThemeFont("font");
        int fontSize = label.GetThemeFontSize("font_size");
        var natural = font.GetMultilineStringSize(label.Text, fontSize: fontSize);
        float width = Mathf.Min(Mathf.Ceil(natural.X) + 2f, widthLimit);
        label.Size = new(width, 0f);
        label.UpdateMinimumSize();
        label.Size = new(width, Mathf.Ceil(label.GetMinimumSize().Y));
        return label.Size;
    }

    private Label AddMessageLabel(string name, Color color)
    {
        var label = new Label
        {
            Name = name, MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_outline_color", new Color(0.02f, 0.05f, 0.08f, 0.92f));
        label.AddThemeConstantOverride("outline_size", 3);
        label.AddThemeConstantOverride("line_spacing", 0);
        _message.AddChild(label);
        return label;
    }
}
