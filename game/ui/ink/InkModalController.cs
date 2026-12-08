using Godot;
using System;

/// <summary>
/// High-level Frostpunk dynamic ink modal/panel controller.
/// Drives easeOutQuart opening (1.35s), easeInQuart closing (0.65s), staggered content reveal
/// at progress >= 0.45 / t >= 0.14 (opacity 0->1, translateY 8px->0, 380ms ease-out),
/// 0.55s radial decision shockwave (TriggerBurst), and zero-cost dormant sleeping.
/// </summary>
[GlobalClass]
public partial class InkModalController : Control
{
    private const float WindDriftScale = 0.0425f;
    private const float BurstCloseDelaySeconds = 0.16f;

    public event Action Opened;
    public event Action Revealed;
    public event Action Closed;
    public event Action<Color> BurstTriggered;

    private InkModalConfig _config = InkModalConfig.ModalDefault;
    private InkModalRenderer _renderer;
    private Control _contentContainer;
    private Vector2 _contentRestPosition;
    private bool _hasContentRestPosition;
    private bool _animateContentOffset = true;

    private InkModalPhase _phase = InkModalPhase.Dormant;
    private float _progress;
    private float _transitionElapsed;
    private float _activeDuration;
    private float _closeStartProgress;
    private float _closeDelayRemaining;

    private bool _contentRevealed;
    private float _contentFadeElapsed;
    private float _contentAlpha;
    private float _contentOffsetY;

    private bool _burstActive;
    private float _burstElapsed;
    private float _burstProgress;

    private float _flowTime;
    private Vector2 _windDir;
    private float _windGale;
    private Vector2 _windOffset;
    private float _timeScale = 1f;
    private float _inkOpacity = 1f;
    private bool _reduceMotion;
    private bool _reduceFlashes;
    private bool _visibleInTree;

    private Action _onRevealed;
    private Action _onComplete;
    private Action _onClosed;

    public InkModalPhase Phase => _phase;
    public float Progress => _progress;
    public float BurstProgress => _burstProgress;
    public bool IsContentRevealed => _contentRevealed;
    public bool IsOpenOrOpening => _phase is InkModalPhase.Opening or InkModalPhase.Open;
    public InkModalConfig Config => _config;
    public InkThemePreset ThemePreset => _renderer?.ThemePreset ?? _config.DefaultTheme;
    public InkQualityTier Quality => _renderer?.Quality ?? _config.DefaultQuality;
    public InkModalRenderer Renderer => _renderer;
    public bool MeasureManagedAllocations { get; set; }
    public long LastProcessAllocatedBytes { get; private set; }
    private bool IsContentFading => _contentRevealed && (_contentAlpha < 1f || _contentOffsetY > 0.001f);
    public float TimeScale
    {
        get => _timeScale;
        set => _timeScale = Mathf.Clamp(value, 0.05f, 4f);
    }

    public static float EaseOutQuart(float t)
    {
        float u = 1f - Mathf.Clamp(t, 0f, 1f);
        return 1f - u * u * u * u;
    }

    public static float EaseInQuart(float t)
    {
        float u = Mathf.Clamp(t, 0f, 1f);
        return u * u * u * u;
    }

    public static float EaseOutCubic(float t)
    {
        float u = 1f - Mathf.Clamp(t, 0f, 1f);
        return 1f - u * u * u;
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = false;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        EnsureRenderer();
        VisibilityChanged += OnVisibilityChanged;
        Sleep();
    }

    public void Configure(InkModalConfig config, Control contentContainer = null, bool animateContentOffset = true)
    {
        config.Validate();
        _config = config;
        _animateContentOffset = animateContentOffset;
        EnsureRenderer();
        _renderer.Configure(config);
        if (contentContainer != null) BindContentContainer(contentContainer);
    }

    public void BindContentContainer(Control contentContainer)
    {
        _contentContainer = contentContainer;
        _hasContentRestPosition = false;
        if (IsInstanceValid(contentContainer)) CaptureRestPosition();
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
        EnsureRenderer();
        _renderer.UpdateTuning(turbulence, flowSpeed, bleedRadius, splatter);
    }

    public void OpenModal(Control targetControl, InkOpenOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(targetControl);
        EnsureRenderer();
        _renderer.BindTarget(targetControl);
        BeginOpen(options);
    }

    public void OpenModal(Rect2 targetRect, InkOpenOptions options = default)
    {
        EnsureRenderer();
        _renderer.SetTargetRect(targetRect);
        BeginOpen(options);
    }

    public void TriggerBurst(Color? color = null)
    {
        EnsureRenderer();
        var effective = color ?? InkThemePalette.For(_renderer.ThemePreset).Burst;
        _renderer.SetBurstColor(color);
        _burstActive = true;
        _burstElapsed = 0f;
        _burstProgress = 0.002f;
        Show();
        SetProcess(true);
        _renderer.RenderFrame(_progress, _flowTime, _burstProgress, _windOffset);
        BurstTriggered?.Invoke(effective);
    }

    public void CloseModal(Action onClosed = null, bool waitForBurstBloom = false)
    {
        _onClosed = onClosed;
        _onRevealed = null;
        _onComplete = null;
        HideContentImmediately();

        if (_phase == InkModalPhase.Dormant && !_burstActive)
        {
            var cb = _onClosed;
            _onClosed = null;
            cb?.Invoke();
            return;
        }

        if (_reduceMotion && !_burstActive)
        {
            CompleteClose();
            return;
        }

        _phase = InkModalPhase.Closing;
        _closeStartProgress = MathF.Max(_progress, 0.001f);
        _transitionElapsed = 0f;
        _activeDuration = _config.CloseDuration;
        _closeDelayRemaining = waitForBurstBloom && _burstActive && !_reduceMotion ? BurstCloseDelaySeconds : 0f;
        SetProcess(true);
    }

    public void ResetImmediate()
    {
        _onRevealed = _onComplete = _onClosed = null;
        _burstActive = false;
        _burstElapsed = _burstProgress = 0f;
        _progress = 0f;
        _phase = InkModalPhase.Dormant;
        HideContentImmediately();
        Sleep();
    }

    public void SetTheme(InkThemePreset theme)
    {
        EnsureRenderer();
        _renderer.SetTheme(theme);
    }

    public void SetQuality(InkQualityTier quality)
    {
        EnsureRenderer();
        _renderer.SetQuality(quality);
    }

    public void SetAppearance(float inkOpacity, bool reduceMotion, bool reduceFlashes)
    {
        _inkOpacity = inkOpacity;
        _reduceMotion = reduceMotion;
        _reduceFlashes = reduceFlashes;
        EnsureRenderer();
        _renderer.SetAppearance(_inkOpacity, _reduceMotion, _reduceFlashes ? 0.35f : 1f);
        if (_reduceMotion && _phase == InkModalPhase.Opening) FinishOpenInstant();
        else if (_reduceMotion && _phase == InkModalPhase.Closing) CompleteClose();
        else UpdateProcessing();
    }

    public void SetWind(Vector2 direction, float gale)
    {
        _windDir = direction;
        _windGale = Mathf.Clamp(gale, 0f, 4f);
    }

    public void StepManual(float deltaSeconds)
    {
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds), deltaSeconds, "Delta must be finite and non-negative.");
        Tick(deltaSeconds);
    }

    public override void _Process(double delta)
    {
        long start = MeasureManagedAllocations ? GC.GetAllocatedBytesForCurrentThread() : 0;
        // Compensate Engine.TimeScale while keeping deterministic --fixed-fps deltas and pause-safe playback.
        float unscaled = (float)(delta / Math.Max(Engine.TimeScale, 1e-4));
        Tick(MathF.Min(0.1f, MathF.Max(0f, unscaled)));
        if (MeasureManagedAllocations) LastProcessAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - start;
    }

    private void BeginOpen(InkOpenOptions options)
    {
        if (options.Theme is { } theme) _renderer.SetTheme(theme);
        _onRevealed = options.OnRevealed;
        _onComplete = options.OnComplete;
        _onClosed = null;
        _closeDelayRemaining = 0f;
        _activeDuration = options.Duration is { } d && d > 0f ? d : _config.OpenDuration;
        _renderer.SetAppearance(_inkOpacity, _reduceMotion, _reduceFlashes ? 0.35f : 1f);

        if (_reduceMotion)
        {
            FinishOpenInstant();
            Opened?.Invoke();
            return;
        }

        StartOpening();
        _contentRevealed = false;
        _contentFadeElapsed = 0f;
        _contentAlpha = 0f;
        _contentOffsetY = _config.ContentOffsetY;
        ApplyContentTransform(visible: false);

        Show();
        SetProcess(true);
        if (_config.RevealNormalizedTime <= 0f && _config.RevealProgress <= 0f) BeginContentReveal();
        _renderer.RenderFrame(_progress, _flowTime, _burstProgress, _windOffset);
        Opened?.Invoke();
    }

    private void StartOpening()
    {
        bool reversing = _phase == InkModalPhase.Closing && _progress > 0.002f;
        _phase = InkModalPhase.Opening;
        if (reversing)
        {
            float clamped = Mathf.Clamp(_progress, 0.002f, 0.999f);
            float invertedT = 1f - MathF.Pow(1f - clamped, 0.25f);
            _transitionElapsed = invertedT * _activeDuration;
        }
        else
        {
            _transitionElapsed = 0f;
            _progress = 0.002f;
        }
    }

    private void FinishOpenInstant()
    {
        _phase = InkModalPhase.Open;
        _progress = 1f;
        _contentRevealed = true;
        _contentAlpha = 1f;
        _contentOffsetY = 0f;
        ApplyContentTransform(visible: true);
        Show();
        _renderer.RenderFrame(_progress, _flowTime, _burstProgress, _windOffset);
        UpdateProcessing();
        FireRevealed();
        FireComplete();
    }

    private void Tick(float deltaSeconds)
    {
        if (_phase == InkModalPhase.Dormant && !_burstActive) return;
        float dt = deltaSeconds * _timeScale;
        if (!_reduceMotion)
        {
            _flowTime += dt;
            _windOffset += _windDir * (dt * (0.25f + _windGale) * WindDriftScale);
        }

        AdvancePhase(dt);
        AdvanceContentReveal(dt);
        AdvanceBurst(dt);

        if (_phase == InkModalPhase.Dormant && !_burstActive)
        {
            CompleteClose();
            return;
        }

        _renderer.RenderFrame(_progress, _flowTime, _burstProgress, _windOffset);
        if (!NeedsProcessing) SetProcess(false);
    }

    private void AdvancePhase(float dt)
    {
        if (_phase == InkModalPhase.Opening)
        {
            _transitionElapsed += dt;
            float t = Mathf.Clamp(_transitionElapsed / _activeDuration, 0f, 1f);
            _progress = EaseOutQuart(t);
            if (!_contentRevealed && (_progress >= _config.RevealProgress || t >= _config.RevealNormalizedTime))
                BeginContentReveal();
            if (t >= 1f)
            {
                _phase = InkModalPhase.Open;
                _progress = 1f;
                if (!_contentRevealed) BeginContentReveal();
                FireComplete();
            }
            return;
        }

        if (_phase == InkModalPhase.Closing)
        {
            if (_closeDelayRemaining > 0f)
            {
                _closeDelayRemaining = MathF.Max(0f, _closeDelayRemaining - dt);
                return;
            }
            _transitionElapsed += dt;
            float t = Mathf.Clamp(_transitionElapsed / _activeDuration, 0f, 1f);
            _progress = _closeStartProgress * (1f - EaseInQuart(t));
            if (t >= 1f || _progress <= 0.001f)
            {
                _progress = 0f;
                _phase = InkModalPhase.Dormant;
            }
        }
    }

    private void BeginContentReveal()
    {
        _contentRevealed = true;
        _contentFadeElapsed = 0f;
        _contentAlpha = 0f;
        _contentOffsetY = _config.ContentOffsetY;
        ApplyContentTransform(visible: true);
        FireRevealed();
    }

    private void AdvanceContentReveal(float dt)
    {
        if (!IsContentFading || _phase is InkModalPhase.Closing or InkModalPhase.Dormant) return;

        _contentFadeElapsed += dt;
        float t = _config.ContentFadeDuration <= 0.001f
            ? 1f
            : Mathf.Clamp(_contentFadeElapsed / _config.ContentFadeDuration, 0f, 1f);
        float eased = EaseOutCubic(t);
        _contentAlpha = eased;
        _contentOffsetY = _config.ContentOffsetY * (1f - eased);
        ApplyContentTransform(visible: true);
    }

    private void AdvanceBurst(float dt)
    {
        if (!_burstActive) return;
        _burstElapsed += dt;
        float t = Mathf.Clamp(_burstElapsed / _config.BurstDuration, 0f, 1f);
        _burstProgress = t;
        if (t < 1f) return;
        _burstActive = false;
        _burstProgress = 0f;
        _renderer.SetBurstColor(null);
    }

    private void CompleteClose()
    {
        _phase = InkModalPhase.Dormant;
        _progress = 0f;
        _burstActive = false;
        _burstProgress = 0f;
        HideContentImmediately();
        Sleep();
        var cb = _onClosed;
        _onClosed = null;
        cb?.Invoke();
        Closed?.Invoke();
    }

    private void HideContentImmediately()
    {
        _contentRevealed = false;
        _contentAlpha = 0f;
        _contentOffsetY = 0f;
        if (!IsInstanceValid(_contentContainer)) return;
        if (_hasContentRestPosition && _animateContentOffset)
            _contentContainer.Position = _contentRestPosition;
        var mod = _contentContainer.Modulate;
        _contentContainer.Modulate = new Color(mod.R, mod.G, mod.B, 0f);
    }

    private void ApplyContentTransform(bool visible)
    {
        if (!IsInstanceValid(_contentContainer)) return;
        if (!_hasContentRestPosition) CaptureRestPosition();
        if (_animateContentOffset)
            _contentContainer.Position = _contentRestPosition + new Vector2(0f, _contentOffsetY);
        var mod = _contentContainer.Modulate;
        _contentContainer.Modulate = new Color(mod.R, mod.G, mod.B, visible ? _contentAlpha : 0f);
    }

    private void CaptureRestPosition()
    {
        if (!IsInstanceValid(_contentContainer)) return;
        _contentRestPosition = _contentContainer.Position;
        _hasContentRestPosition = true;
    }

    public void RefreshContentRestPosition()
    {
        if (!IsInstanceValid(_contentContainer)) return;
        _contentRestPosition = _contentContainer.Position - (_animateContentOffset ? new Vector2(0f, _contentOffsetY) : Vector2.Zero);
        _hasContentRestPosition = true;
    }

    private void FireRevealed()
    {
        var cb = _onRevealed;
        _onRevealed = null;
        cb?.Invoke();
        Revealed?.Invoke();
    }

    private void FireComplete()
    {
        var cb = _onComplete;
        _onComplete = null;
        cb?.Invoke();
    }

    private void Sleep()
    {
        _renderer?.SetDormant();
        Hide();
        SetProcess(false);
    }

    private bool NeedsProcessing => _burstActive || _phase is InkModalPhase.Opening or InkModalPhase.Closing ||
        (_phase == InkModalPhase.Open && (IsContentFading || (_visibleInTree && !_reduceMotion)));

    private void OnVisibilityChanged()
    {
        _visibleInTree = IsVisibleInTree();
        UpdateProcessing();
    }

    private void UpdateProcessing() => SetProcess(NeedsProcessing);

    private void EnsureRenderer()
    {
        if (IsInstanceValid(_renderer)) return;
        _renderer = new InkModalRenderer { Name = "InkRenderer" };
        AddChild(_renderer);
        MoveChild(_renderer, 0);
    }
}
