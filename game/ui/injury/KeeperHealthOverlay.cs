using Godot;
using System;
using System.Globalization;
using Watcher.Domain.Keeper;

internal sealed partial class KeeperHealthOverlay : CanvasLayer
{
    private const int PresentationLayer = 7;
    private const int FullHealth = (int)KeeperVitals.FullHealth;
    private const float CrisisHealthThreshold = 45f;
    private const int ReadoutFontSize = 24;
    private const int ReadoutOutlineSize = 3;
    private const float ReadoutInsetX = 40f, ReadoutInsetY = 36f;
    private const float ReadoutSeconds = 2.4f, ReadoutFadeSeconds = 0.3f;
    private const float HitSeconds = 0.44f;
    private const float MaxEchoDamage = 20f;
    private const double MaxEyeStepSeconds = 0.05d;
    private const string ShaderPath = "res://game/ui/injury/keeper_health.gdshader";
    private static readonly StringName TreatmentUniform = "treatment";
    private static readonly StringName ReadoutTheme = "SeaInkTelemetry";
    private static readonly Color ReadoutInk = InkThemePalette.Abyssal.TextPrimary;
    private static readonly Color CrisisInk = InkThemePalette.Crimson.AccentBright;
    private static readonly Color OutlineInk = new(0.02f, 0.055f, 0.085f, 0.92f);

    private ShaderMaterial _material;
    private ColorRect _surface;
    private InkModalController _badgeInk;
    private PanelContainer _readoutBox;
    private Label _readout;
    private Vector4 _treatment;
    private float _health = FullHealth;
    private float _readoutRemaining, _hitRemaining, _hitStrength;
    private float _readoutOpacity = 1f;
    private int _readoutFontSize = ReadoutFontSize;
    private int _displayedPercent = -1;
    private bool _presenting = true;
    private bool _paused;
    private bool _desiredVisible = true;
    private bool _reducedMotion;
    private bool _warmingCanvas;
    private bool _badgeOpen;
    private bool _crisisReadout;
    private InkQualityTier _inkQuality = InkQualityTier.Balanced;

    internal EyeTransition Eyes { get; } = new();
    internal bool IsReadoutVisible => _readoutRemaining > 0f || _badgeOpen;

    public KeeperHealthOverlay() => Eyes.TargetChanged += OnEyeTargetChanged;

    public override void _Ready()
    {
        Layer = PresentationLayer;
        ProcessMode = ProcessModeEnum.Always;
        _desiredVisible = Visible;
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
        _badgeInk = new InkModalController { Name = "HealthBadgeInk" };
        AddChild(_badgeInk);
        _badgeInk.Configure(InkModalConfig.HudCard, null, animateContentOffset: false);
        _badgeInk.Closed += Refresh;

        var style = new StyleBoxEmpty { ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 6, ContentMarginBottom = 6 };
        _readoutBox = new PanelContainer
        {
            Name = "HealthBadge",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _readoutBox.AddThemeStyleboxOverride("panel", style);
        AddChild(_readoutBox);
        _readoutBox.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomLeft);
        _readoutBox.GrowVertical = Control.GrowDirection.Begin;
        _readoutBox.OffsetLeft = _readoutBox.OffsetRight = ReadoutInsetX;
        _readoutBox.OffsetTop = _readoutBox.OffsetBottom = -ReadoutInsetY;

        _readout = new Label
        {
            Name = "HealthReadout",
            Theme = SeaInkAssets.Theme,
            ThemeTypeVariation = ReadoutTheme,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _readout.AddThemeFontSizeOverride("font_size", _readoutFontSize);
        _readout.AddThemeColorOverride("font_color", ReadoutInk);
        _readout.AddThemeColorOverride("font_outline_color", OutlineInk);
        _readout.AddThemeConstantOverride("outline_size", ReadoutOutlineSize);
        _readoutBox.AddChild(_readout);
    }

    internal void SetInkQuality(InkQualityTier quality)
    {
        _inkQuality = quality;
        _badgeInk?.SetQuality(quality);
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
        if (showReadout && !Eyes.IsClosing) _readoutRemaining = ReadoutSeconds;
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

    internal void SetPresenting(bool presenting, bool paused = false)
    {
        if (_presenting == presenting && _paused == paused) return;
        _presenting = presenting;
        _paused = paused;
        Refresh();
    }

    private void OnEyeTargetChanged()
    {
        if (Eyes.IsClosing) _readoutRemaining = 0f;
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
        // Cap a single handoff frame delta so opening from black cannot skip the hold and initial slit.
        Eyes.Advance(Math.Min(delta, MaxEyeStepSeconds));
        _hitRemaining = Mathf.Max(0f, _hitRemaining - seconds);
        _readoutRemaining = Mathf.Max(0f, _readoutRemaining - seconds);
        Refresh();
    }

    private void Refresh()
    {
        if (_surface == null) return;
        bool surfaceVisible = _presenting && (_health < FullHealth || Eyes.Closure > 0f);
        bool readoutVisible = _presenting && !Eyes.IsClosing && _readoutRemaining > 0f;
        if (surfaceVisible) ApplyTreatment();
        if (readoutVisible) ApplyReadoutOpacity();
        SyncBadgeInk(readoutVisible);
        _surface.Visible = surfaceVisible || _warmingCanvas;
        _readoutBox.Visible = readoutVisible;
        bool visible = surfaceVisible || readoutVisible || _warmingCanvas ||
            (_badgeInk != null && _badgeInk.Phase != InkModalPhase.Dormant);
        if (visible != _desiredVisible)
        {
            _desiredVisible = visible;
            Visible = visible;
        }
        SetProcess(_presenting && !_paused && (Eyes.IsMoving || _hitRemaining > 0f || _readoutRemaining > 0f));
    }

    private void SyncBadgeInk(bool readoutVisible)
    {
        if (_badgeInk == null) return;
        bool crisis = _health < CrisisHealthThreshold;
        var theme = crisis ? InkThemePreset.Crimson : InkThemePreset.Abyssal;
        if (crisis != _crisisReadout)
        {
            _crisisReadout = crisis;
            _readout?.AddThemeColorOverride("font_color", crisis ? CrisisInk : ReadoutInk);
        }

        if (readoutVisible)
        {
            _badgeInk.SetQuality(_inkQuality);
            _badgeInk.SetAppearance(0.92f, _reducedMotion, _reducedMotion);
            if (!_badgeOpen)
            {
                _badgeOpen = true;
                _badgeInk.OpenModal(_readoutBox, new InkOpenOptions(Theme: theme));
            }
            else
            {
                _badgeInk.SetTheme(theme);
            }
        }
        else if (_badgeOpen)
        {
            _badgeOpen = false;
            if (_reducedMotion || !_presenting) _badgeInk.ResetImmediate();
            else _badgeInk.CloseModal();
        }
    }

    private void ApplyTreatment()
    {
        Vector4 next = Eyes.Closure >= 1f ? new(0f, 0f, 1f, 0f)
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
        _readoutBox.Modulate = new Color(1f, 1f, 1f, opacity);
    }
}
