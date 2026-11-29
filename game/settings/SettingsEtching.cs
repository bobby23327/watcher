using Godot;
using System;

public partial class SettingsEtching : ColorRect
{
    private enum Mark { Slider = 5, Toggle = 6 }
    private const float ToggleWidth = 36f, ToggleHeight = 26f;
    private static readonly StringName MarkParameter = "mark", SizeParameter = "size_pixels",
        PositionParameter = "position", ActiveParameter = "active", FocusParameter = "focus";

    private Control _source;
    private ShaderMaterial _etching;

    internal static SettingsEtching Attach(Control source, Shader shader)
    {
        bool toggle = source is CheckButton;
        if (!toggle && source is not HSlider)
            throw new ArgumentException("The etching needs a slider or toggle.", nameof(source));
        if (source.GetNodeOrNull<SettingsEtching>("Etching") is { } existing)
        {
            existing._etching.Shader = shader;
            return existing;
        }
        source.ThemeTypeVariation = toggle ? "SeaInkEtchedToggle" : "SeaInkEtchedSlider";
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter(MarkParameter, (int)(toggle ? Mark.Toggle : Mark.Slider));
        var overlay = new SettingsEtching { Name = "Etching", Material = material, _etching = material,
            _source = source, MouseFilter = MouseFilterEnum.Ignore };
        source.AddChild(overlay);
        overlay.Fit(toggle);
        return overlay;
    }

    public override void _Ready()
    {
        Resized += Measure;
        _source.FocusEntered += RefreshFocus;
        _source.FocusExited += RefreshFocus;
        if (_source is HSlider slider) slider.ValueChanged += RefreshPosition;
        if (_source is CheckButton toggle) toggle.Toggled += RefreshToggle;
        Refresh();
    }

    public override void _ExitTree()
    {
        _source.FocusEntered -= RefreshFocus;
        _source.FocusExited -= RefreshFocus;
        if (_source is HSlider slider) slider.ValueChanged -= RefreshPosition;
        if (_source is CheckButton toggle) toggle.Toggled -= RefreshToggle;
    }

    internal void Refresh()
    {
        if (_source is HSlider slider) RefreshPosition(slider.Value);
        if (_source is CheckButton toggle) RefreshToggle(toggle.ButtonPressed);
        RefreshFocus();
        Measure();
    }

    internal void Measure()
    {
        var pixels = Size * GetGlobalTransformWithCanvas().Scale * GetWindow().GetFinalTransform().Scale;
        _etching.SetShaderParameter(SizeParameter, pixels.Max(Vector2.One));
    }

    private void Fit(bool toggle)
    {
        SetAnchorsAndOffsetsPreset(toggle ? LayoutPreset.CenterRight : LayoutPreset.FullRect);
        if (!toggle) return;
        OffsetLeft = -ToggleWidth;
        OffsetTop = -ToggleHeight * .5f;
        OffsetBottom = ToggleHeight * .5f;
    }

    private void RefreshFocus() => _etching.SetShaderParameter(FocusParameter, _source.HasFocus() ? 1f : 0f);

    private void RefreshPosition(double _) => _etching.SetShaderParameter(PositionParameter, ((HSlider)_source).Ratio);

    private void RefreshToggle(bool pressed) => _etching.SetShaderParameter(ActiveParameter, pressed);
}
