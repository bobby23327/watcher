using Godot;
using System;

public enum InkThemePreset
{
    Abyssal,
    Charcoal,
    Frost,
    Crimson,
}

public enum InkQualityTier
{
    Low,
    Balanced,
    Ultra,
}

public enum InkModalPhase
{
    Dormant,
    Opening,
    Open,
    Closing,
}

public readonly record struct InkThemePalette(
    Color Core,
    Color Edge,
    Color Burst,
    Color Accent,
    Color AccentBright,
    Color Border,
    Color BorderFocused,
    Color SurfaceFill,
    Color SurfaceHover,
    Color TextPrimary,
    Color TextMuted)
{
    // Deep-sea default palette calibrated for high legibility on watcher's HDR 2D canvas.
    public static InkThemePalette Abyssal { get; } = new(
        Core: new Color(0.030f, 0.068f, 0.096f, 1f),
        Edge: new Color(0.135f, 0.295f, 0.395f, 1f),
        Burst: new Color(0.280f, 0.660f, 0.820f, 1f),
        Accent: new Color(0.28f, 0.68f, 0.82f, 1f),
        AccentBright: new Color(0.50f, 0.86f, 0.96f, 1f),
        Border: new Color(0.36f, 0.60f, 0.71f, 0.52f),
        BorderFocused: new Color(0.49f, 0.86f, 0.96f, 0.96f),
        SurfaceFill: new Color(0.045f, 0.105f, 0.145f, 0.82f),
        SurfaceHover: new Color(0.095f, 0.215f, 0.280f, 0.92f),
        TextPrimary: new Color(0.93f, 0.96f, 0.97f, 1f),
        TextMuted: new Color(0.62f, 0.74f, 0.80f, 1f));

    // Exact spec palettes: charcoal, frost, crimson.
    public static InkThemePalette Charcoal { get; } = new(
        Core: new Color(0.043f, 0.055f, 0.072f, 1f),
        Edge: new Color(0.015f, 0.020f, 0.028f, 1f),
        Burst: new Color(0.380f, 0.130f, 0.070f, 1f),
        Accent: new Color(0.72f, 0.44f, 0.28f, 1f),
        AccentBright: new Color(0.92f, 0.64f, 0.42f, 1f),
        Border: new Color(0.45f, 0.50f, 0.56f, 0.52f),
        BorderFocused: new Color(0.88f, 0.60f, 0.40f, 0.95f),
        SurfaceFill: new Color(0.065f, 0.080f, 0.102f, 0.84f),
        SurfaceHover: new Color(0.130f, 0.155f, 0.190f, 0.92f),
        TextPrimary: new Color(0.93f, 0.94f, 0.95f, 1f),
        TextMuted: new Color(0.66f, 0.70f, 0.74f, 1f));

    public static InkThemePalette Frost { get; } = new(
        Core: new Color(0.045f, 0.078f, 0.108f, 1f),
        Edge: new Color(0.160f, 0.300f, 0.400f, 1f),
        Burst: new Color(0.240f, 0.560f, 0.720f, 1f),
        Accent: new Color(0.36f, 0.76f, 0.90f, 1f),
        AccentBright: new Color(0.62f, 0.91f, 0.99f, 1f),
        Border: new Color(0.42f, 0.68f, 0.80f, 0.55f),
        BorderFocused: new Color(0.60f, 0.90f, 0.99f, 0.96f),
        SurfaceFill: new Color(0.065f, 0.125f, 0.172f, 0.84f),
        SurfaceHover: new Color(0.125f, 0.245f, 0.325f, 0.92f),
        TextPrimary: new Color(0.94f, 0.97f, 0.99f, 1f),
        TextMuted: new Color(0.66f, 0.80f, 0.87f, 1f));

    public static InkThemePalette Crimson { get; } = new(
        Core: new Color(0.085f, 0.028f, 0.032f, 1f),
        Edge: new Color(0.360f, 0.075f, 0.068f, 1f),
        Burst: new Color(0.620f, 0.140f, 0.100f, 1f),
        Accent: new Color(0.84f, 0.30f, 0.24f, 1f),
        AccentBright: new Color(0.98f, 0.48f, 0.40f, 1f),
        Border: new Color(0.76f, 0.28f, 0.24f, 0.58f),
        BorderFocused: new Color(0.98f, 0.46f, 0.38f, 0.96f),
        SurfaceFill: new Color(0.140f, 0.048f, 0.052f, 0.86f),
        SurfaceHover: new Color(0.255f, 0.085f, 0.088f, 0.94f),
        TextPrimary: new Color(0.97f, 0.93f, 0.92f, 1f),
        TextMuted: new Color(0.82f, 0.65f, 0.64f, 1f));

    public static InkThemePalette For(InkThemePreset preset) => preset switch
    {
        InkThemePreset.Abyssal => Abyssal,
        InkThemePreset.Charcoal => Charcoal,
        InkThemePreset.Frost => Frost,
        InkThemePreset.Crimson => Crimson,
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported ink theme preset."),
    };
}

public readonly record struct InkModalConfig
{
    public const float DefaultOpenDuration = 1.35f;
    public const float DefaultCloseDuration = 0.65f;
    public const float DefaultBurstDuration = 0.55f;
    public const float DefaultTurbulence = 1.70f;
    public const float DefaultFlowSpeed = 0.60f;
    public const float DefaultBleedRadius = 76.0f;
    public const float DefaultSplatter = 0.85f;
    public const float DefaultMaxDpr = 1.50f;
    public const float DefaultRevealProgress = 0.45f;
    public const float DefaultRevealNormalizedTime = 0.14f;
    public const float DefaultContentFadeDuration = 0.38f;
    public const float DefaultContentOffsetY = 8.0f;
    public const float ReferenceShortEdge = 1080.0f;

    public float OpenDuration { get; init; }
    public float CloseDuration { get; init; }
    public float BurstDuration { get; init; }
    public float Turbulence { get; init; }
    public float FlowSpeed { get; init; }
    public float BleedRadius { get; init; }
    public float Splatter { get; init; }
    public float MaxDpr { get; init; }
    public float CornerRadius { get; init; }
    public float RevealProgress { get; init; }
    public float RevealNormalizedTime { get; init; }
    public float ContentFadeDuration { get; init; }
    public float ContentOffsetY { get; init; }
    public InkThemePreset DefaultTheme { get; init; }
    public InkQualityTier DefaultQuality { get; init; }

    public static InkModalConfig ModalDefault { get; } = new()
    {
        OpenDuration = DefaultOpenDuration,
        CloseDuration = DefaultCloseDuration,
        BurstDuration = DefaultBurstDuration,
        Turbulence = DefaultTurbulence,
        FlowSpeed = DefaultFlowSpeed,
        BleedRadius = DefaultBleedRadius,
        Splatter = DefaultSplatter,
        MaxDpr = DefaultMaxDpr,
        CornerRadius = 6.0f,
        RevealProgress = DefaultRevealProgress,
        RevealNormalizedTime = DefaultRevealNormalizedTime,
        ContentFadeDuration = DefaultContentFadeDuration,
        ContentOffsetY = DefaultContentOffsetY,
        DefaultTheme = InkThemePreset.Abyssal,
        DefaultQuality = InkQualityTier.Balanced,
    };

    public static InkModalConfig FloatingPanel { get; } = ModalDefault with
    {
        BleedRadius = 46.0f,
        Splatter = 0.72f,
    };

    public static InkModalConfig HudCaption { get; } = ModalDefault with
    {
        OpenDuration = 0.28f,
        CloseDuration = 0.24f,
        Turbulence = 1.25f,
        FlowSpeed = 0.525f,
        BleedRadius = 22.0f,
        Splatter = 0.30f,
        RevealProgress = 0.0f,
        RevealNormalizedTime = 0.0f,
        ContentFadeDuration = 0.08f,
        ContentOffsetY = 4.0f,
    };

    public static InkModalConfig HudCard { get; } = ModalDefault with
    {
        OpenDuration = 0.35f,
        CloseDuration = 0.25f,
        Turbulence = 1.20f,
        FlowSpeed = 0.475f,
        BleedRadius = 20.0f,
        Splatter = 0.25f,
        RevealProgress = 0.0f,
        RevealNormalizedTime = 0.0f,
        ContentFadeDuration = 0.12f,
        ContentOffsetY = 3.0f,
    };

    public static InkModalConfig HudPrompt { get; } = HudCard with
    {
        Turbulence = 0.95f,
        BleedRadius = 10.0f,
        Splatter = 0.15f,
    };

    public static InkModalConfig HudSideNotice { get; } = HudCaption with
    {
        OpenDuration = 0.34f,
        CloseDuration = 0.28f,
        Turbulence = 1.35f,
        FlowSpeed = 0.50f,
        BleedRadius = 24.0f,
        Splatter = 0.28f,
    };

    public void Validate()
    {
        RequirePositive(OpenDuration, nameof(OpenDuration));
        RequirePositive(CloseDuration, nameof(CloseDuration));
        RequirePositive(BurstDuration, nameof(BurstDuration));
        RequireNonNegative(Turbulence, nameof(Turbulence));
        RequireNonNegative(FlowSpeed, nameof(FlowSpeed));
        RequireNonNegative(BleedRadius, nameof(BleedRadius));
        RequireNonNegative(Splatter, nameof(Splatter));
        RequirePositive(MaxDpr, nameof(MaxDpr));
        RequireNonNegative(CornerRadius, nameof(CornerRadius));
        RequireNonNegative(ContentFadeDuration, nameof(ContentFadeDuration));
    }

    public static float MaxReachPixels(float bleedPx, float turbulence, float scale) =>
        bleedPx * (0.95f * turbulence + 0.35f) + (32.0f * turbulence + 48.0f) * scale;

    public static float DprLimitFor(InkQualityTier tier) => tier switch
    {
        InkQualityTier.Low => 1.0f,
        InkQualityTier.Balanced => 1.5f,
        InkQualityTier.Ultra => 2.0f,
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Unsupported ink quality tier."),
    };

    internal static InkQualityTier FromRenderPreset(RenderQualityPreset preset) => preset switch
    {
        RenderQualityPreset.Performance => InkQualityTier.Low,
        RenderQualityPreset.Balanced => InkQualityTier.Balanced,
        RenderQualityPreset.Quality => InkQualityTier.Ultra,
        _ => InkQualityTier.Balanced,
    };

    private static void RequirePositive(float value, string name)
    {
        if (!float.IsFinite(value) || value <= 0f)
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be a finite positive number.");
    }

    private static void RequireNonNegative(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0f)
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be a finite non-negative number.");
    }
}

public readonly record struct InkOpenOptions(
    InkThemePreset? Theme = null,
    float? Duration = null,
    Action OnRevealed = null,
    Action OnComplete = null);
