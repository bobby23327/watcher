using Godot;
using System;
using System.Globalization;
using Watcher.Domain.Keeper;

internal sealed partial class KeeperHealthOverlay : CanvasLayer
{
    private const int PresentationLayer = 7;
    private const int FullHealth = (int)KeeperVitals.FullHealth;
    private const int ReadoutFontSize = 24;
    private const int ReadoutOutlineSize = 4;
    private const float ReadoutInsetX = 36f, ReadoutInsetY = 34f;
    private const float ReadoutSeconds = 2.4f, ReadoutFadeSeconds = 0.3f;
    private const float HitSeconds = 0.44f;
    private const float MaxEchoDamage = 20f;
    private const string ShaderPath = "res://game/ui/injury/keeper_health.gdshader";
    private static readonly StringName TreatmentUniform = "treatment";
    private static readonly StringName ReadoutTheme = "SeaInkTelemetry";
    private static readonly Color ReadoutInk = new("#e5dbcb");
    private static readonly Color OutlineInk = new("#11191e");

    private ShaderMaterial _material;
    private ColorRect _surface;
    private Label _readout;
    private Vector4 _treatment;
    private float _health = FullHealth;
    private float _readoutRemaining, _hitRemaining, _hitStrength;
    private float _readoutOpacity = 1f;
    private int _readoutFontSize = ReadoutFontSize;
    private int _displayedPercent = -1;
    private bool _presenting = true;
    private bool _reducedMotion;
    private bool _warmingCanvas;

    internal EyeTransition Eyes { get; } = new();

    public KeeperHealthOverlay() => Eyes.TargetChanged += OnEyeTargetChanged;

    public override void _Ready()
    {
        Layer = PresentationLayer;
        ProcessMode = ProcessModeEnum.Always;
        _material = new ShaderMaterial { Shader = SeaInkAssets.Load<Shader>(ShaderPath) };
        _surface = SeaInkAssets.Surface(_material);
        _surface.Name = "VisionTreatment";
        AddChild(_surface);
        _surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        BuildReadout();
        // Compile the transparent treatment on the real viewport before the first injury.
        _warmingCanvas = RenderingServer.GetRenderingDevice() != null;
        if (_warmingCanvas) RenderingServer.FramePostDraw += FinishCanvasWarmup;
        UpdateReadoutText();
        Refresh();
    }

    private void FinishCanvasWarmup()
    {
        RenderingServer.FramePostDraw -= FinishCanvasWarmup;
        _warmingCanvas = false;
        Refresh();
    }

    public override void _ExitTree()
    {
        if (_warmingCanvas) RenderingServer.FramePostDraw -= FinishCanvasWarmup;
        _warmingCanvas = false;
    }

    private void BuildReadout()
    {
        _readout = new Label
        {
            Name = "HealthReadout", Theme = SeaInkAssets.Theme, ThemeTypeVariation = ReadoutTheme,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _readout.AddThemeFontSizeOverride("font_size", _readoutFontSize);
        _readout.AddThemeColorOverride("font_color", ReadoutInk);
        _readout.AddThemeColorOverride("font_outline_color", OutlineInk);
        _readout.AddThemeConstantOverride("outline_size", ReadoutOutlineSize);
        AddChild(_readout);
        _readout.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        _readout.GrowVertical = Control.GrowDirection.Begin;
        _readout.OffsetLeft = _readout.OffsetRight = ReadoutInsetX;
        _readout.OffsetTop = _readout.OffsetBottom = -ReadoutInsetY;
    }

    internal void Present(float health, bool showReadout, bool reducedMotion)
    {
        if (!float.IsFinite(health) || health is < 0f or > FullHealth)
            throw new ArgumentOutOfRangeException(nameof(health), health, "Health must be a finite percentage.");
        if (!showReadout && _health == health && _reducedMotion == reducedMotion) return;

        if (reducedMotion || health > _health) _hitRemaining = 0f;
        else if (showReadout && health < _health) BeginHit(_health - health);
        _health = health;
        _reducedMotion = reducedMotion;
        if (showReadout && Eyes.IsOpen) _readoutRemaining = ReadoutSeconds;
        UpdateReadoutText();
        Refresh();
    }

    internal void SetTextScale(float scale)
    {
        if (!float.IsFinite(scale) || scale is < UiPreferences.DefaultTextScale or > UiPreferences.MaxTextScale)
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Health readout scale must be within the interface settings range.");
        int size = Mathf.RoundToInt(ReadoutFontSize * scale);
        if (_readoutFontSize == size) return;
        _readoutFontSize = size;
        _readout?.AddThemeFontSizeOverride("font_size", size);
    }

    internal void SetPresenting(bool presenting)
    {
        if (_presenting == presenting) return;
        _presenting = presenting;
        Refresh();
    }

    private void OnEyeTargetChanged()
    {
        if (!Eyes.IsOpen) _readoutRemaining = 0f;
        Refresh();
    }

    private void BeginHit(float damage)
    {
        _hitStrength = Mathf.Max(HitEcho(), Mathf.Min(1f, damage / MaxEchoDamage));
        _hitRemaining = HitSeconds;
    }

    public override void _Process(double delta)
    {
        float seconds = (float)delta;
        Eyes.Advance(delta);
        _hitRemaining = Mathf.Max(0f, _hitRemaining - seconds);
        _readoutRemaining = Mathf.Max(0f, _readoutRemaining - seconds);
        Refresh();
    }

    private void Refresh()
    {
        if (_surface == null) return;
        bool surfaceVisible = _presenting && (_health < FullHealth || Eyes.Closure > 0f);
        bool readoutVisible = _presenting && Eyes.IsOpen && _readoutRemaining > 0f;
        if (surfaceVisible) ApplyTreatment();
        if (readoutVisible) ApplyReadoutOpacity();
        _surface.Visible = surfaceVisible || _warmingCanvas;
        _readout.Visible = readoutVisible;
        Visible = surfaceVisible || readoutVisible || _warmingCanvas;
        SetProcess(_presenting && (Eyes.IsMoving || _hitRemaining > 0f || _readoutRemaining > 0f));
    }

    private void ApplyTreatment()
    {
        Vector4 next = Eyes.IsClosed ? new(0f, 0f, 1f, 0f)
            : new(1f - _health / FullHealth, HitEcho(), Eyes.Closure, _reducedMotion ? 1f : 0f);
        if (_treatment == next) return;
        _treatment = next;
        _material.SetShaderParameter(TreatmentUniform, next);
    }

    private float HitEcho()
    {
        float remaining = _hitRemaining / HitSeconds;
        return _hitStrength * remaining * remaining;
    }

    private void UpdateReadoutText()
    {
        if (_readout == null || _readoutRemaining <= 0f) return;
        int percent = DisplayPercent(_health);
        if (percent == _displayedPercent) return;
        _displayedPercent = percent;
        _readout.Text = percent.ToString(CultureInfo.InvariantCulture) + "%";
    }

    internal static int DisplayPercent(float health) => health switch
    {
        0f => 0,
        FullHealth => FullHealth,
        _ => Mathf.Clamp(Mathf.CeilToInt(health), 1, FullHealth - 1),
    };

    private void ApplyReadoutOpacity()
    {
        float opacity = _reducedMotion ? 1f : Mathf.Min(1f, _readoutRemaining / ReadoutFadeSeconds);
        if (_readoutOpacity == opacity) return;
        _readoutOpacity = opacity;
        _readout.Modulate = new Color(1f, 1f, 1f, opacity);
    }
}
