using Godot;

internal partial class NarrativeOverlay
{
    private const int CaptionFontSize = 24;
    private const int SpeakerFontSize = 17;
    private const int NoteFontSize = 22;
    private const float BottomInset = 105f;
    private const float MaximumTextWidth = 760f;
    private const float LeftRightFeather = 40f;
    private const float TopBottomFeather = 22f;
    private const float SignalGap = 7f;
    private const float SignalLineGap = 6f;
    private const float ClearScreenFraction = 0.65f;
    private static readonly float EdgeDepth = (1f - Mathf.Sqrt(ClearScreenFraction)) * 0.5f;
    private static readonly Vector2 SignalSize = new(30f, 24f);
    private static readonly Vector2 Feather = new(LeftRightFeather, TopBottomFeather);
    private static readonly Vector2 CaptionPadding = new(12f, 7f);
    private static readonly Color RadioPaper = new("#d9d3c7");
    private static readonly Color SignalBrass = new("#c4af88");
    private MeshInstance2D _discoveryEdge;
    private Control _message;
    private ColorRect _ink, _captionBacking, _signal;
    private Label _voice, _body;
    private Vector2 _bodyOrigin;

    private void BuildVisuals()
    {
        _discoveryEdge = new MeshInstance2D { Name = "DiscoveryEdge", Mesh = BuildEdgeMesh(), Visible = false };
        AddChild(_discoveryEdge);
        _message = new Control { Name = "Message", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_message);
        _ink = AddInkRect("LocalInk");
        _captionBacking = AddInkRect("CaptionBacking");
        _signal = AddInkRect("RadioSignal");
        _signal.Size = SignalSize;
        _voice = AddMessageLabel("Speaker", SignalBrass);
        _voice.AddThemeFontSizeOverride("font_size", SpeakerFontSize);
        _body = AddMessageLabel("Text", RadioPaper);
    }

    private void ShowMessage()
    {
        bool radio = _shown == Content.Caption;
        _body.Text = radio ? _caption : _note;
        _body.AddThemeFontSizeOverride("font_size", radio ? _captionAppearance.ScaleFontSize(CaptionFontSize) : _noteFontSize);
        _signal.Visible = _voice.Visible = radio && _captionAppearance.ShowSpeaker;
        _captionBacking.Visible = radio && _captionAppearance.BackgroundOpacity > 0f;
        _captionBacking.Color = _captionAppearance.BackgroundColor;
        _ink.Visible = !radio || _captionBacking.Visible;
        _discoveryEdge.Visible = !radio;
        if (_voice.Visible)
        {
            _voice.Text = _speaker;
            _voice.AddThemeFontSizeOverride("font_size", _captionAppearance.ScaleFontSize(SpeakerFontSize));
        }
        Layout();
    }

    private void Layout()
    {
        if (_shown == Content.None) return;
        bool radio = _shown == Content.Caption;
        float widthLimit = Mathf.Clamp(Size.X - 2f * LeftRightFeather, SignalSize.X + SignalGap + 1f, MaximumTextWidth);
        Vector2 bodySize = FitLabel(_body, widthLimit);
        Vector2 header = _voice.Visible ? LayoutSignal(widthLimit) : Vector2.Zero;
        float width = Mathf.Max(bodySize.X, header.X);
        float height = bodySize.Y + header.Y;
        _message.Size = new(width, height);
        _message.Position = new((Size.X - width) * 0.5f, Size.Y - BottomInset - height);
        _ink.Position = -Feather;
        _ink.Size = new Vector2(width, height) + 2f * Feather;
        _captionBacking.Position = -CaptionPadding;
        _captionBacking.Size = new Vector2(width, height) + 2f * CaptionPadding;
        _bodyOrigin = new((width - bodySize.X) * 0.5f, header.Y);
        if (_voice.Visible) CenterSignal(width, header.X);
        if (!radio) _discoveryEdge.Scale = Size;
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
        _signalMaterial.SetShaderParameter(SizePixelsUniform, _signal.Size * _signal.GetScreenTransform().Scale.Abs());
    }

    private static Vector2 FitLabel(Label label, float widthLimit)
    {
        var font = label.GetThemeFont("font");
        int fontSize = label.GetThemeFontSize("font_size");
        var natural = font.GetMultilineStringSize(label.Text, fontSize: fontSize);
        float width = Mathf.Min(Mathf.Ceil(natural.X) + 2f, widthLimit);
        // Wrapped minimum height depends on the current width, which can still be zero on the first line.
        label.Size = new(width, 0f);
        label.UpdateMinimumSize();
        label.Size = new(width, Mathf.Ceil(label.GetMinimumSize().Y));
        return label.Size;
    }

    private ColorRect AddInkRect(string name)
    {
        var rect = new ColorRect { Name = name, MouseFilter = MouseFilterEnum.Ignore };
        _message.AddChild(rect);
        return rect;
    }

    private Label AddMessageLabel(string name, Color color)
    {
        var label = new Label
        {
            Name = name, MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        label.AddThemeColorOverride("font_color", color);
        label.AddThemeColorOverride("font_outline_color", new("#111b20"));
        label.AddThemeConstantOverride("outline_size", 3);
        label.AddThemeConstantOverride("line_spacing", 0);
        _message.AddChild(label);
        return label;
    }

    private static ArrayMesh BuildEdgeMesh()
    {
        float inset = EdgeDepth;
        float far = 1f - inset;
        Vector2[] points =
        [
            new(0f, 0f), new(1f, 0f), new(1f, 1f), new(0f, 1f),
            new(inset, inset), new(far, inset), new(far, far), new(inset, far)
        ];
        int[] triangles = [0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7];
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points;
        arrays[(int)Mesh.ArrayType.TexUV] = points;
        arrays[(int)Mesh.ArrayType.Index] = triangles;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: Mesh.ArrayFormat.FlagUse2DVertices);
        return mesh;
    }
}
