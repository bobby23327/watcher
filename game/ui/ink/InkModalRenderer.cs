using Godot;
using System;

/// <summary>
/// GPU shader overlay that renders a tightly-bounded Frostpunk procedural ink surface behind a UI rect.
/// Renders directly onto the host Canvas at <= maxDpr (zero extra VRAM/copy) and automatically caps
/// internal pixel ratio via a SubViewport on ultra-high-DPI displays.
/// </summary>
public sealed partial class InkModalRenderer : Control
{
    public const string ModalShaderPath = "res://game/ui/ink/frost_ink_modal.gdshader";
    public const string ApertureShaderPath = "res://game/ui/ink/frost_ink_aperture.gdshader";

    private static readonly StringName QuadOriginUniform = "u_quad_origin";
    private static readonly StringName QuadSizeUniform = "u_quad_size";
    private static readonly StringName RectCenterUniform = "u_rect_center";
    private static readonly StringName RectHalfSizeUniform = "u_rect_half_size";
    private static readonly StringName CornerRadiusUniform = "u_corner_radius";
    private static readonly StringName ProgressUniform = "u_progress";
    private static readonly StringName TimeUniform = "u_time";
    private static readonly StringName TurbulenceUniform = "u_turbulence";
    private static readonly StringName FlowSpeedUniform = "u_flow_speed";
    private static readonly StringName BleedPxUniform = "u_bleed_px";
    private static readonly StringName SplatterUniform = "u_splatter";
    private static readonly StringName ScaleUniform = "u_scale";
    private static readonly StringName MaxReachUniform = "u_max_reach";
    private static readonly StringName BurstUniform = "u_burst";
    private static readonly StringName BurstIntensityUniform = "u_burst_intensity";
    private static readonly StringName WindOffsetUniform = "u_wind_offset";
    private static readonly StringName InkOpacityUniform = "u_ink_opacity";
    private static readonly StringName ReduceMotionUniform = "u_reduce_motion";
    private static readonly StringName QualityUniform = "u_quality";
    private static readonly StringName CoreColorUniform = "u_core_color";
    private static readonly StringName EdgeColorUniform = "u_edge_color";
    private static readonly StringName BurstColorUniform = "u_burst_color";

    private ShaderMaterial _material;
    private ColorRect _directQuad;
    private SubViewport _scaledViewport;
    private ColorRect _scaledQuad;
    private TextureRect _scaledBlit;
    private Control _trackedTarget;
    private Viewport _hostViewport;

    private InkModalConfig _config = InkModalConfig.ModalDefault;
    private InkThemePreset _theme = InkThemePreset.Abyssal;
    private InkQualityTier _quality = InkQualityTier.Balanced;
    private Rect2 _cachedRect;
    private Rect2 _lastQuadBounds;
    private Vector2 _lastViewportSize;
    private Vector2 _lastPhysicalSize;
    private float _maxReachPx;
    private float _scale = 1f;
    private float _renderScale = 1f;
    private float _inkOpacity = 1f;
    private float _burstIntensity = 1f;
    private bool _reduceMotion;
    private bool _usingScaledViewport;
    private bool _hasTargetRect;
    private bool _dirtyBounds = true;
    private bool _dormant = true;
    private bool _signalsConnected;
    private Color? _burstColorOverride;

    public bool IsDormant => _dormant;
    public float CurrentMaxReach => _maxReachPx;
    public Rect2 CurrentQuadBounds => _lastQuadBounds;
    public InkQualityTier Quality => _quality;
    public InkThemePreset ThemePreset => _theme;

    public static Shader LoadModalShader() => LoadShader(ModalShaderPath);
    public static Shader LoadApertureShader() => LoadShader(ApertureShaderPath);

    private static Shader LoadShader(string path) => GD.Load<Shader>(path)
        ?? throw new InvalidOperationException($"Missing Frostpunk ink shader '{path}'.");

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = false;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _material = new ShaderMaterial { Shader = LoadModalShader() };
        _directQuad = new ColorRect
        {
            Name = "InkQuad",
            MouseFilter = MouseFilterEnum.Ignore,
            Material = _material,
            Visible = false,
        };
        AddChild(_directQuad);

        ConnectTreeSignals();
        ApplyConfigUniforms();
        ApplyThemeUniforms();
        ApplyQualityUniforms();
        SetDormant();
    }

    public override void _EnterTree()
    {
        if (_material != null) ConnectTreeSignals();
    }

    public override void _ExitTree()
    {
        DetachTarget();
        DisconnectTreeSignals();
    }

    private void ConnectTreeSignals()
    {
        if (_signalsConnected) return;
        _hostViewport = GetViewport();
        if (IsInstanceValid(_hostViewport)) _hostViewport.SizeChanged += MarkBoundsDirty;
        Resized += MarkBoundsDirty;
        _signalsConnected = true;
    }

    private void DisconnectTreeSignals()
    {
        if (!_signalsConnected) return;
        if (IsInstanceValid(_hostViewport)) _hostViewport.SizeChanged -= MarkBoundsDirty;
        _hostViewport = null;
        Resized -= MarkBoundsDirty;
        _signalsConnected = false;
    }

    public void Configure(InkModalConfig config)
    {
        config.Validate();
        _config = config;
        _theme = config.DefaultTheme;
        _quality = config.DefaultQuality;
        _dirtyBounds = true;
        if (_material == null) return;
        ApplyConfigUniforms();
        ApplyThemeUniforms();
        ApplyQualityUniforms();
    }

    public void UpdateTuning(float turbulence, float flowSpeed, float bleedRadius, float splatter)
    {
        _config = _config with
        {
            Turbulence = MathF.Max(0f, turbulence),
            FlowSpeed = MathF.Max(0f, flowSpeed),
            BleedRadius = MathF.Max(0f, bleedRadius),
            Splatter = MathF.Max(0f, splatter),
        };
        _dirtyBounds = true;
        if (_material == null) return;
        ApplyConfigUniforms();
        if (!_dormant) SyncBoundsIfNeeded();
    }

    public void BindTarget(Control target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (ReferenceEquals(_trackedTarget, target))
        {
            RefreshTargetRect();
            return;
        }
        DetachTarget();
        _trackedTarget = target;
        _trackedTarget.Resized += OnTargetGeometryChanged;
        _trackedTarget.ItemRectChanged += OnTargetGeometryChanged;
        _trackedTarget.VisibilityChanged += OnTargetGeometryChanged;
        RefreshTargetRect();
    }

    public void SetTargetRect(Rect2 viewportRect)
    {
        if (!viewportRect.Position.IsFinite() || !viewportRect.Size.IsFinite() ||
            viewportRect.Size.X <= 0f || viewportRect.Size.Y <= 0f)
            throw new ArgumentOutOfRangeException(nameof(viewportRect), viewportRect, "Ink modal rect must have positive finite dimensions.");
        DetachTarget();
        _cachedRect = viewportRect;
        _hasTargetRect = true;
        _dirtyBounds = true;
    }

    public void DetachTarget()
    {
        if (!IsInstanceValid(_trackedTarget))
        {
            _trackedTarget = null;
            return;
        }
        _trackedTarget.Resized -= OnTargetGeometryChanged;
        _trackedTarget.ItemRectChanged -= OnTargetGeometryChanged;
        _trackedTarget.VisibilityChanged -= OnTargetGeometryChanged;
        _trackedTarget = null;
    }

    public void SetTheme(InkThemePreset theme)
    {
        _theme = theme;
        if (_material != null) ApplyThemeUniforms();
    }

    public void SetQuality(InkQualityTier quality)
    {
        if (_quality == quality) return;
        _quality = quality;
        _dirtyBounds = true;
        if (_material == null) return;
        ApplyQualityUniforms();
        if (!_dormant) SyncBoundsIfNeeded();
    }

    public void SetAppearance(float inkOpacity, bool reduceMotion, float burstIntensity)
    {
        _inkOpacity = Mathf.Clamp(inkOpacity, 0f, 1.5f);
        _reduceMotion = reduceMotion;
        _burstIntensity = Mathf.Clamp(burstIntensity, 0f, 1.5f);
        if (_material == null) return;
        _material.SetShaderParameter(InkOpacityUniform, _inkOpacity);
        _material.SetShaderParameter(ReduceMotionUniform, _reduceMotion ? 1f : 0f);
        _material.SetShaderParameter(BurstIntensityUniform, _burstIntensity);
    }

    public void SetBurstColor(Color? color)
    {
        _burstColorOverride = color;
        if (_material == null) return;
        var palette = InkThemePalette.For(_theme);
        _material.SetShaderParameter(BurstColorUniform, color ?? palette.Burst);
    }

    public void RenderFrame(float progress, float timeSeconds, float burst, Vector2 windOffset)
    {
        if (_material == null) return;
        if (progress <= 0.001f && burst <= 0.001f)
        {
            if (!_dormant) SetDormant();
            return;
        }

        if (_dirtyBounds || _dormant || !_hasTargetRect) SyncBoundsIfNeeded(burst > 0.001f);
        if (!_hasTargetRect) return;

        if (_dormant) WakeSurfaces();
        _material.SetShaderParameter(ProgressUniform, Mathf.Clamp(progress, 0f, 1f));
        _material.SetShaderParameter(TimeUniform, timeSeconds);
        _material.SetShaderParameter(BurstUniform, Mathf.Clamp(burst, 0f, 1f));
        _material.SetShaderParameter(WindOffsetUniform, windOffset);
    }

    public void SetDormant()
    {
        _dormant = true;
        if (_material != null)
        {
            _material.SetShaderParameter(ProgressUniform, 0f);
            _material.SetShaderParameter(BurstUniform, 0f);
        }
        if (IsInstanceValid(_directQuad)) _directQuad.Visible = false;
        if (IsInstanceValid(_scaledBlit)) _scaledBlit.Visible = false;
        if (IsInstanceValid(_scaledViewport))
            _scaledViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        Visible = false;
    }

    private void WakeSurfaces()
    {
        _dormant = false;
        Visible = true;
        if (_usingScaledViewport)
        {
            _directQuad.Visible = false;
            _scaledBlit.Visible = true;
            _scaledViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        }
        else
        {
            _directQuad.Visible = true;
            if (IsInstanceValid(_scaledBlit)) _scaledBlit.Visible = false;
            if (IsInstanceValid(_scaledViewport))
                _scaledViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        }
    }

    private void OnTargetGeometryChanged()
    {
        RefreshTargetRect();
        if (!_dormant) SyncBoundsIfNeeded();
    }

    private void MarkBoundsDirty()
    {
        if (IsInstanceValid(_trackedTarget)) RefreshTargetRect();
        _dirtyBounds = true;
        if (!_dormant) SyncBoundsIfNeeded();
    }

    private void RefreshTargetRect()
    {
        if (!IsInstanceValid(_trackedTarget)) return;
        Rect2 rect = _trackedTarget.GetGlobalRect();
        if (!rect.Size.IsFinite() || rect.Size.X <= 0f || rect.Size.Y <= 0f) return;
        if (_hasTargetRect && rect == _cachedRect) return;
        _cachedRect = rect;
        _hasTargetRect = true;
        _dirtyBounds = true;
    }

    private void SyncBoundsIfNeeded(bool forceBurstExpansion = false)
    {
        if (!IsInstanceValid(_hostViewport)) _hostViewport = GetViewport();
        if (!IsInstanceValid(_hostViewport)) return;
        if (IsInstanceValid(_trackedTarget)) RefreshTargetRect();
        if (!_hasTargetRect) return;

        Vector2 logicalViewport = _hostViewport.GetVisibleRect().Size;
        Vector2 physicalViewport = PhysicalViewportSize(logicalViewport);
        if (logicalViewport.X <= 0f || logicalViewport.Y <= 0f) return;

        float shortEdge = MathF.Min(logicalViewport.X, logicalViewport.Y);
        _scale = shortEdge / InkModalConfig.ReferenceShortEdge;
        float bleedPx = _config.BleedRadius * _scale;
        _maxReachPx = InkModalConfig.MaxReachPixels(bleedPx, _config.Turbulence, _scale);

        // Account for the +14 logical px ink padding inside the shader so tendrils never clip.
        float reach = (forceBurstExpansion ? _maxReachPx * 1.15f : _maxReachPx) + 18f * _scale;
        Vector2 min = (_cachedRect.Position - new Vector2(reach, reach)).Max(Vector2.Zero);
        Vector2 max = (_cachedRect.End + new Vector2(reach, reach)).Min(logicalViewport);
        Vector2 quadSize = (max - min).Max(Vector2.One);
        Rect2 quadBounds = new(min, quadSize);

        UpdateRenderMode(physicalViewport, logicalViewport, quadBounds);
        _lastQuadBounds = quadBounds;
        _lastViewportSize = logicalViewport;
        _lastPhysicalSize = physicalViewport;
        _dirtyBounds = false;

        Vector2 halfSize = _cachedRect.Size * 0.5f;
        Vector2 center = _cachedRect.Position + halfSize;
        _material.SetShaderParameter(QuadOriginUniform, quadBounds.Position);
        _material.SetShaderParameter(QuadSizeUniform, quadBounds.Size);
        _material.SetShaderParameter(RectCenterUniform, center);
        _material.SetShaderParameter(RectHalfSizeUniform, halfSize);
        _material.SetShaderParameter(CornerRadiusUniform, _config.CornerRadius * _scale);
        _material.SetShaderParameter(BleedPxUniform, bleedPx);
        _material.SetShaderParameter(ScaleUniform, _scale);
        _material.SetShaderParameter(MaxReachUniform, _maxReachPx);
    }

    private void UpdateRenderMode(Vector2 physicalViewport, Vector2 logicalViewport, Rect2 quadBounds)
    {
        // Effective DPR relative to 1080p reference short edge; cap via SubViewport only when exceeded.
        float effectiveDpr = MathF.Min(physicalViewport.X, physicalViewport.Y) / InkModalConfig.ReferenceShortEdge;
        float maxDpr = MathF.Min(_config.MaxDpr, InkModalConfig.DprLimitFor(_quality));
        bool needScaled = RenderingServer.GetRenderingDevice() != null && effectiveDpr > maxDpr + 0.05f;
        _renderScale = needScaled ? maxDpr / effectiveDpr : 1f;
        _usingScaledViewport = needScaled;

        Vector2 localOrigin = quadBounds.Position - GlobalPosition;
        if (needScaled)
        {
            EnsureScaledViewport();
            Vector2 pixelRatio = physicalViewport / logicalViewport;
            Vector2I targetPixels = new(
                Math.Max(2, Mathf.CeilToInt(quadBounds.Size.X * pixelRatio.X * _renderScale)),
                Math.Max(2, Mathf.CeilToInt(quadBounds.Size.Y * pixelRatio.Y * _renderScale)));
            if (_scaledViewport.Size != targetPixels) _scaledViewport.Size = targetPixels;
            _scaledQuad.Position = Vector2.Zero;
            _scaledQuad.Size = targetPixels;
            _scaledBlit.Position = localOrigin;
            _scaledBlit.Size = quadBounds.Size;
            _directQuad.Visible = false;
            if (!_dormant)
            {
                _scaledBlit.Visible = true;
                _scaledViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
            }
        }
        else
        {
            _directQuad.Position = localOrigin;
            _directQuad.Size = quadBounds.Size;
            if (IsInstanceValid(_scaledBlit)) _scaledBlit.Visible = false;
            if (IsInstanceValid(_scaledViewport))
                _scaledViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            if (!_dormant) _directQuad.Visible = true;
        }
    }

    private void EnsureScaledViewport()
    {
        if (IsInstanceValid(_scaledViewport)) return;
        _scaledViewport = new SubViewport
        {
            Name = "InkDprViewport",
            TransparentBg = true,
            Disable3D = true,
            GuiDisableInput = true,
            UseHdr2D = _hostViewport?.UseHdr2D ?? true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        _scaledQuad = new ColorRect
        {
            Name = "ScaledInkQuad",
            MouseFilter = MouseFilterEnum.Ignore,
            Material = _material,
        };
        _scaledViewport.AddChild(_scaledQuad);
        AddChild(_scaledViewport);

        _scaledBlit = new TextureRect
        {
            Name = "ScaledInkBlit",
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            Texture = _scaledViewport.GetTexture(),
            Visible = false,
        };
        AddChild(_scaledBlit);
    }

    private Vector2 PhysicalViewportSize(Vector2 logicalViewport)
    {
        if (_hostViewport is Window window) return window.Size;
        if (_hostViewport is SubViewport sub) return sub.Size;
        return logicalViewport;
    }

    private void ApplyConfigUniforms()
    {
        _material.SetShaderParameter(TurbulenceUniform, _config.Turbulence);
        _material.SetShaderParameter(FlowSpeedUniform, _config.FlowSpeed);
        _material.SetShaderParameter(SplatterUniform, _config.Splatter);
        _material.SetShaderParameter(InkOpacityUniform, _inkOpacity);
        _material.SetShaderParameter(ReduceMotionUniform, _reduceMotion ? 1f : 0f);
        _material.SetShaderParameter(BurstIntensityUniform, _burstIntensity);
    }

    private void ApplyThemeUniforms()
    {
        var palette = InkThemePalette.For(_theme);
        _material.SetShaderParameter(CoreColorUniform, palette.Core);
        _material.SetShaderParameter(EdgeColorUniform, palette.Edge);
        _material.SetShaderParameter(BurstColorUniform, _burstColorOverride ?? palette.Burst);
    }

    private void ApplyQualityUniforms() =>
        _material.SetShaderParameter(QualityUniform, (int)_quality);
}
