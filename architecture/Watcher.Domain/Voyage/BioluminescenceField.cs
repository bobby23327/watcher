using System;

namespace Watcher.Domain.Voyage;

public readonly record struct BioluminescenceBeltSpec(
    string Id,
    string DisplayName,
    float ChartX,
    float ChartZ,
    float HalfLengthMeters,
    float HalfWidthMeters,
    float OrientationRadians,
    float BaseIntensity,
    float BreathPhaseOffset)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id))
            throw new ArgumentException("Bioluminescence belt requires a non-empty Id.", nameof(Id));
        if (!float.IsFinite(ChartX) || !float.IsFinite(ChartZ))
            throw new ArgumentOutOfRangeException(nameof(ChartX), "Bioluminescence belt center must be finite.");
        if (!float.IsFinite(HalfLengthMeters) || HalfLengthMeters <= 0f)
            throw new ArgumentOutOfRangeException(nameof(HalfLengthMeters), "Half-length must be positive.");
        if (!float.IsFinite(HalfWidthMeters) || HalfWidthMeters <= 0f)
            throw new ArgumentOutOfRangeException(nameof(HalfWidthMeters), "Half-width must be positive.");
        if (!float.IsFinite(OrientationRadians) || !float.IsFinite(BreathPhaseOffset))
            throw new ArgumentOutOfRangeException(nameof(OrientationRadians), "Angles must be finite.");
        if (!float.IsFinite(BaseIntensity) || BaseIntensity < 0f || BaseIntensity > 1f)
            throw new ArgumentOutOfRangeException(nameof(BaseIntensity), "Base intensity must lie in [0, 1].");
    }
}

public readonly record struct BioluminescenceStepInput(
    float DeltaSeconds,
    float WaveClockSeconds,
    float ObserverChartX,
    float ObserverChartZ,
    float SunElevationY,
    bool CloudWallActive,
    float CloudWallCover,
    float AnomalyWeight,
    bool Enabled,
    bool IgnoreDaylight,
    float IntensityScale);

public readonly record struct BioluminescenceSample(
    bool Active,
    string BeltId,
    string BeltDisplayName,
    float ChartX,
    float ChartZ,
    float HalfLengthMeters,
    float HalfWidthMeters,
    float OrientationRadians,
    float Intensity,
    float NightFactor,
    float DistanceToObserverMeters,
    bool IsPinned);

public static class BioluminescenceBeltCatalog
{
    public static readonly BioluminescenceBeltSpec[] NorthReach =
    [
        new("watch_kittiwake_channel", "南主航道（WATCH → 基蒂韦克）",
            25f, 760f, 210f, 88f, 1.48f, 0.92f, 0.0f),
        new("watch_legacy_channel", "西南航道（WATCH → 旧双岛）",
            -540f, 500f, 200f, 85f, 2.46f, 0.90f, 1.1f),
        new("watch_spit_channel", "东航道（WATCH → 浅潮沙嘴）",
            420f, 175f, 175f, 76f, 0.16f, 0.86f, 2.3f),
        new("anomaly_belt_south", "锋前磁异常南带（旧双岛 ↔ 基蒂韦克）",
            -560f, 1260f, 220f, 95f, 0.58f, 1.00f, 3.4f),
        new("platform_west_lane", "钻井平台西航道（浅潮沙嘴 ↔ 基蒂韦克）",
            390f, 990f, 190f, 82f, 2.02f, 0.88f, 4.6f),
        new("wrack_northeast_drift", "东北潮带（浮木礁湾近海）",
            920f, -220f, 185f, 80f, -0.34f, 0.85f, 5.2f),
        new("shoal_north_drift", "北向潮带（残标环礁近海）",
            260f, -780f, 195f, 84f, -1.24f, 0.88f, 0.7f),
    ];
}

public sealed class BioluminescenceFieldState
{
    public const float ActivationRangeMeters = 1400f;
    public const float SwitchHysteresisMeters = 45f;
    public const float ImmediateSwapDistanceMeters = 650f;
    public const float TransitionFadeSeconds = 1.2f;
    private const float BreathFrequencyRadPerSec = 0.42f;
    private const float BreathFloor = 0.88f;
    private const float BreathSpan = 0.12f;
    private const float TidalDriftAmplitudeMeters = 14f;
    private const float TidalDriftFrequencyRadPerSec = 0.055f;
    private const float AstroNightStartNegSunY = 0.02f;
    private const float AstroNightFullNegSunY = 0.18f;
    private const float CloudWallDarkStart = 0.45f;
    private const float CloudWallDarkFull = 0.85f;
    private const float CloudWallDarkMax = 0.82f;
    private const float DeadCalmDampWeight = 0.55f;
    private const float VisibilityEpsilon = 0.001f;

    private readonly BioluminescenceBeltSpec[] _belts;
    private int _activeIndex = -1;
    private int _pendingIndex = -1;
    private float _transitionEnvelope = 1f;
    private BioluminescenceBeltSpec? _pinnedBelt;

    public BioluminescenceFieldState(BioluminescenceBeltSpec[] belts)
    {
        ArgumentNullException.ThrowIfNull(belts);
        for (int i = 0; i < belts.Length; i++) belts[i].Validate();
        _belts = belts;
    }

    public bool HasPinnedBelt => _pinnedBelt.HasValue;

    public void PinBelt(BioluminescenceBeltSpec belt)
    {
        belt.Validate();
        _pinnedBelt = belt;
        _pendingIndex = -1;
        _transitionEnvelope = 1f;
    }

    public void ClearPinnedBelt()
    {
        _pinnedBelt = null;
        _pendingIndex = -1;
        _transitionEnvelope = 1f;
    }

    public void Reset()
    {
        _pinnedBelt = null;
        _activeIndex = -1;
        _pendingIndex = -1;
        _transitionEnvelope = 1f;
    }

    public static float EvaluateDarkness(
        float sunElevationY,
        bool cloudWallActive,
        float cloudWallCover,
        float anomalyWeight,
        bool ignoreDaylight)
    {
        if (!float.IsFinite(sunElevationY))
            throw new ArgumentOutOfRangeException(nameof(sunElevationY));
        if (!float.IsFinite(cloudWallCover))
            throw new ArgumentOutOfRangeException(nameof(cloudWallCover));
        if (!float.IsFinite(anomalyWeight))
            throw new ArgumentOutOfRangeException(nameof(anomalyWeight));

        if (ignoreDaylight) return 1f;

        float astroNight = SmoothStep(AstroNightStartNegSunY, AstroNightFullNegSunY, -sunElevationY);
        float stormDark = cloudWallActive
            ? SmoothStep(CloudWallDarkStart, CloudWallDarkFull, Clamp01(cloudWallCover)) * CloudWallDarkMax
            : 0f;
        float darkness = MathF.Max(astroNight, stormDark);
        float calmAttenuation = 1f - DeadCalmDampWeight * Clamp01(anomalyWeight);
        return Clamp01(darkness * calmAttenuation);
    }

    public BioluminescenceSample Step(in BioluminescenceStepInput input)
    {
        ValidateInput(in input);
        float nightFactor = EvaluateDarkness(
            input.SunElevationY,
            input.CloudWallActive,
            input.CloudWallCover,
            input.AnomalyWeight,
            input.IgnoreDaylight);

        float scale = MathF.Max(0f, MathF.Min(1.5f, input.IntensityScale));
        if (!input.Enabled || scale <= VisibilityEpsilon)
            return Inactive(nightFactor);

        if (_pinnedBelt is { } pinned)
            return BuildSample(pinned, in input, nightFactor, scale, envelope: 1f, isPinned: true);

        if (_belts.Length == 0)
            return Inactive(nightFactor);

        int nearest = FindNearestBelt(input.ObserverChartX, input.ObserverChartZ, out float nearestDist);
        if (nearest < 0 || nearestDist > ActivationRangeMeters)
        {
            _activeIndex = -1;
            _pendingIndex = -1;
            _transitionEnvelope = 1f;
            return Inactive(nightFactor);
        }

        UpdateActiveBeltTransition(nearest, input.ObserverChartX, input.ObserverChartZ, input.DeltaSeconds);
        if (_activeIndex < 0) return Inactive(nightFactor);

        ref readonly var chosen = ref _belts[_activeIndex];
        return BuildSample(chosen, in input, nightFactor, scale, _transitionEnvelope, isPinned: false);
    }

    private void UpdateActiveBeltTransition(int nearest, float obsX, float obsZ, float delta)
    {
        if (_activeIndex < 0)
        {
            _activeIndex = nearest;
            _pendingIndex = -1;
            _transitionEnvelope = 1f;
            return;
        }

        float currentDist = DistanceToBelt(_belts[_activeIndex], obsX, obsZ);
        float nearestDist = DistanceToBelt(_belts[nearest], obsX, obsZ);
        if (nearest != _activeIndex && nearestDist + SwitchHysteresisMeters < currentDist)
        {
            if (currentDist >= ImmediateSwapDistanceMeters)
            {
                _activeIndex = nearest;
                _pendingIndex = -1;
                _transitionEnvelope = 1f;
                return;
            }
            _pendingIndex = nearest;
        }
        else if (nearest == _activeIndex)
        {
            _pendingIndex = -1;
        }

        float step = delta > 0f ? delta / TransitionFadeSeconds : 1f;
        if (_pendingIndex >= 0)
        {
            _transitionEnvelope = MathF.Max(0f, _transitionEnvelope - step);
            if (_transitionEnvelope <= 0f)
            {
                _activeIndex = _pendingIndex;
                _pendingIndex = -1;
            }
        }
        else if (_transitionEnvelope < 1f)
        {
            _transitionEnvelope = MathF.Min(1f, _transitionEnvelope + step);
        }
    }

    private BioluminescenceSample BuildSample(
        in BioluminescenceBeltSpec belt,
        in BioluminescenceStepInput input,
        float nightFactor,
        float scale,
        float envelope,
        bool isPinned)
    {
        float alongX = MathF.Cos(belt.OrientationRadians);
        float alongZ = MathF.Sin(belt.OrientationRadians);
        float drift = isPinned
            ? 0f
            : MathF.Sin(input.WaveClockSeconds * TidalDriftFrequencyRadPerSec + belt.BreathPhaseOffset)
              * TidalDriftAmplitudeMeters;
        float cx = belt.ChartX + alongX * drift;
        float cz = belt.ChartZ + alongZ * drift;
        float dist = Distance(input.ObserverChartX - cx, input.ObserverChartZ - cz);

        float breath = BreathFloor + BreathSpan * (0.5f + 0.5f
            * MathF.Sin(input.WaveClockSeconds * BreathFrequencyRadPerSec + belt.BreathPhaseOffset));
        float intensity = Clamp01(belt.BaseIntensity * breath * scale * envelope);
        bool active = nightFactor > VisibilityEpsilon && intensity > VisibilityEpsilon;

        return new BioluminescenceSample(
            active,
            belt.Id,
            belt.DisplayName,
            cx,
            cz,
            belt.HalfLengthMeters,
            belt.HalfWidthMeters,
            belt.OrientationRadians,
            intensity,
            nightFactor,
            dist,
            isPinned);
    }

    private int FindNearestBelt(float obsX, float obsZ, out float bestDistance)
    {
        int bestIndex = -1;
        bestDistance = float.PositiveInfinity;
        for (int i = 0; i < _belts.Length; i++)
        {
            float d = DistanceToBelt(_belts[i], obsX, obsZ);
            if (d < bestDistance)
            {
                bestDistance = d;
                bestIndex = i;
            }
        }
        return bestIndex;
    }

    private static float DistanceToBelt(in BioluminescenceBeltSpec belt, float obsX, float obsZ) =>
        Distance(obsX - belt.ChartX, obsZ - belt.ChartZ);

    private static float Distance(float dx, float dz) => MathF.Sqrt(dx * dx + dz * dz);

    private static BioluminescenceSample Inactive(float nightFactor) =>
        new(false, string.Empty, string.Empty, 0f, 0f, 0f, 0f, 0f, 0f, nightFactor, float.PositiveInfinity, false);

    private static void ValidateInput(in BioluminescenceStepInput input)
    {
        if (!float.IsFinite(input.DeltaSeconds) || input.DeltaSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(input), "DeltaSeconds must be finite and non-negative.");
        if (!float.IsFinite(input.WaveClockSeconds))
            throw new ArgumentOutOfRangeException(nameof(input), "WaveClockSeconds must be finite.");
        if (!float.IsFinite(input.ObserverChartX) || !float.IsFinite(input.ObserverChartZ))
            throw new ArgumentOutOfRangeException(nameof(input), "Observer coordinates must be finite.");
        if (!float.IsFinite(input.IntensityScale))
            throw new ArgumentOutOfRangeException(nameof(input), "IntensityScale must be finite.");
    }

    private static float Clamp01(float value) => value <= 0f ? 0f : (value >= 1f ? 1f : value);

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }
}
