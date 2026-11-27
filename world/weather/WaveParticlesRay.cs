using Godot;

[Tool]
public partial class WaveParticlesRay : RefCounted
{
    public enum Birth
    {
        NewWindWave,
        EstablishedSea,
    }

    private const float DepthBreakingLossPerSecond = 1.45f;
    private const float MaxHeadingChangePerSecond = 1.8f;
    private const float RockCoverForReflection = 0.5f;
    private const float ReflectedClearanceM = 0.001f;
    public const float DeepGroupRatio = 0.5f;
    public const float ReflectedAmplitude = 0.55f;
    public const float ExtinctionPerSecond = 0.013f;
    public const float BirthSeconds = 2.0f;
    public const float FadeSeconds = 4.5f;
    public static readonly Vector2 SpawnRadius = new Vector2(37.0f, 103.0f);
    public static readonly Vector2 FairLengthM = new Vector2(12.5f, 21.0f);
    public static readonly Vector2 StormLengthM = new Vector2(15.0f, 29.0f);
    public static readonly Vector2 LifetimeSeconds = new Vector2(24.0f, 48.0f);
    public static readonly Vector2 DirectionSpread = new Vector2(0.65f, 1.07f);
    // The three quadrature samples represent one finite band. Squared reconstruction weights sum to one.
    public static readonly Vector3 SpectralKRatios = new Vector3(0.7f, 1.0f, 1.46f);
    public static readonly Vector3 SpectralFrequencyRatios = new Vector3(0.83666003f, 1.0f, 1.2083046f);
    public static readonly Vector3 SpectralWeights = new Vector3(0.4f, 0.84852814f, 0.34641016f);
    // RMS relative group-speed spread from the three deep-water frequencies and their energy weights.
    public const float GroupSpeedSpread = 0.098309f;
    public static readonly Vector2 AlongRadiusInWaves = new Vector2(0.64f, 0.88f);
    public static readonly Vector2 CrestRadiusInWaves = new Vector2(0.88f, 1.58f);
    public Vector2 Center = Vector2.Zero;
    public Vector2 Heading = Vector2.Right;
    public Vector3 Phases = Vector3.Zero;
    public Vector3 WaveNumbers = Vector3.Zero;
    public float AlongRadius = 0.0f;
    public float CrestRadius = 0.0f;
    public float Age = 0.0f;
    public float Lifetime = 0.0f;
    public float Amplitude = 0.0f;
    private float _deepK = 0.0f;
    private float _deepSpeed = 0.0f;
    private float _sourceAmplitude = 0.0f;
    private float _sourceRadius = 0.0f;
    private float _dispersiveSpread = 0.0f;

    public void Spawn(Vector2 wind, float squall, RandomNumberGenerator rng, Birth birth, CoastalBathymetry bed,
        float windGain = 1.0f, float offshoreRiseMeters = 0)
    {
        Center = SeedPosition(rng, bed, offshoreRiseMeters);
        var spread = Mathf.Lerp(DirectionSpread.X, DirectionSpread.Y, squall);
        Heading = wind.Rotated(rng.RandfRange(-spread, spread));
        float exposure = bed.WindExposure(Center, wind);
        var lengths = FairLengthM.Lerp(StormLengthM, squall);
        var wavelength = rng.RandfRange(lengths.X, lengths.Y) * Mathf.Lerp(0.65f, 1.0f, exposure);
        _deepK = Mathf.Tau / wavelength;
        _deepSpeed = Mathf.Sqrt(FiniteDepthWave.Gravity / _deepK);
        var sourcePhase = _deepK * Center.Dot(Heading);
        Phases = (Vector3.One * (rng.Randf() * Mathf.Tau) + sourcePhase * (SpectralKRatios - Vector3.One)).PosMod(Mathf.Tau);
        _sourceRadius = wavelength * rng.RandfRange(AlongRadiusInWaves.X, AlongRadiusInWaves.Y);
        CrestRadius = wavelength * rng.RandfRange(CrestRadiusInWaves.X, CrestRadiusInWaves.Y);
        _sourceAmplitude = rng.RandfRange(0.58f, 1.18f) * exposure * windGain;
        Lifetime = rng.RandfRange(LifetimeSeconds.X, LifetimeSeconds.Y);
        Age = birth == Birth.EstablishedSea ? rng.RandfRange(BirthSeconds, Lifetime - FadeSeconds) : 0.0f;
        float depth = bed.DepthAt(Center, offshoreRiseMeters);
        var wave = ResolveBand(depth);
        _dispersiveSpread = GroupSpread(depth, wave.GroupSpeed) * Age;
        UpdateProfile(wave.GroupSpeed, depth);
    }

    private const int EmissionAxes = 8;

    private static Vector2 SeedPosition(RandomNumberGenerator rng, CoastalBathymetry bed, float offshoreRiseMeters)
    {
        var radius = Mathf.Sqrt(Mathf.Lerp(SpawnRadius.X * SpawnRadius.X, SpawnRadius.Y * SpawnRadius.Y, rng.Randf()));
        var start = Vector2.FromAngle(rng.Randf() * Mathf.Tau) * radius;
        // A channel can expose only a narrow arc when both opposing headlands intercept the first diameter.
        for (int axis = 0; axis < EmissionAxes; axis++)
        {
            var candidate = start.Rotated(axis * Mathf.Pi / EmissionAxes);
            if (bed.DepthAt(candidate, offshoreRiseMeters) > FiniteDepthWave.MinNavigableDepthM) return candidate;
            if (bed.DepthAt(-candidate, offshoreRiseMeters) > FiniteDepthWave.MinNavigableDepthM) return -candidate;
        }
        throw new System.InvalidOperationException($"The surveyed wave emission circle at {radius:F2} m has no open water.");
    }

    public void Advance(float seconds, CoastalBathymetry bed, float offshoreRiseMeters = 0) =>
        AdvanceWithBarriers(seconds, bed, offshoreRiseMeters, WaveBarrierSegments.Empty);

    internal void AdvanceWithBarriers(float seconds, CoastalBathymetry bed, float offshoreRiseMeters, WaveBarrierSegments barriers)
    {
        Age += seconds;
        float depth = bed.DepthAt(Center, offshoreRiseMeters);
        var wave = ResolveBand(depth);
        if (wave.RefractionRate > 0.0f)
            Refract(bed.DepthGradient(Center, offshoreRiseMeters), wave.RefractionRate, seconds);
        if (!Travel(wave.GroupSpeed * seconds, bed, offshoreRiseMeters, barriers))
            return;
        var intrinsic = _deepK * _deepSpeed * SpectralFrequencyRatios;
        Phases = (Phases + (intrinsic - wave.GroupSpeed * WaveNumbers) * seconds).PosMod(Mathf.Tau);
        _dispersiveSpread += GroupSpread(depth, wave.GroupSpeed) * seconds;
        float unbroken = UpdateProfile(wave.GroupSpeed, depth);
        float broken = Mathf.Max(0, unbroken - Amplitude);
        _sourceAmplitude *= Mathf.Exp(-DepthBreakingLossPerSecond * broken * seconds);
    }

    private FiniteDepthWave ResolveBand(float depth)
    {
        var middle = FiniteDepthWave.Resolve(_deepK, depth);
        float low = FiniteDepthWave.ResolveWaveNumber(_deepK * SpectralKRatios.X, depth);
        float high = FiniteDepthWave.ResolveWaveNumber(_deepK * SpectralKRatios.Z, depth);
        WaveNumbers = new Vector3(low, middle.WaveNumber, high);
        return middle;
    }

    private float GroupSpread(float depth, float groupSpeed) =>
        groupSpeed * GroupSpeedSpread * Mathf.Tanh(WaveNumbers.Y * Mathf.Max(0, depth));

    private void Refract(Vector2 gradient, float rate, float seconds)
    {
        float turn = -rate * Heading.Cross(gradient);
        Heading = Heading.Rotated(Mathf.Clamp(turn, -MaxHeadingChangePerSecond, MaxHeadingChangePerSecond) * seconds);
    }

    private bool Travel(float distance, CoastalBathymetry bed, float offshoreRiseMeters, WaveBarrierSegments barriers)
    {
        var next = Center + distance * Heading;
        bool hitBarrier = barriers.TryHit(Center, next, out var contact);
        if (hitBarrier) next = Center.Lerp(next, contact.Fraction);
        var sounding = bed.SampleWaterColumn(next, offshoreRiseMeters);
        if (sounding.X >= FiniteDepthWave.MinNavigableDepthM)
        {
            Center = next;
            if (hitBarrier)
            {
                // Restart on the incident side so the same triangle seam cannot consume energy twice.
                Center += contact.Normal * ReflectedClearanceM;
                Reflect(contact.Normal);
            }
            return true;
        }
        var normal = bed.DepthGradient(next, offshoreRiseMeters).Normalized();
        if (sounding.Y >= RockCoverForReflection && Heading.Dot(normal) < 0)
        {
            Reflect(normal);
            return true;
        }
        // A grounded packet runs out on sediment. Keeping it alive would seed standing crests over dry sand.
        Age = Lifetime;
        Amplitude = 0;
        return false;
    }

    private void Reflect(Vector2 normal)
    {
        Heading = Heading.Bounce(normal).Normalized();
        _sourceAmplitude *= ReflectedAmplitude;
    }

    private float UnbrokenAmplitude(float groupSpeed)
    {
        var envelope = Mathf.SmoothStep(0.0f, BirthSeconds, Age) * Mathf.SmoothStep(0.0f, FadeSeconds, Lifetime - Age);
        float actionGain = Mathf.Sqrt(_deepSpeed * DeepGroupRatio / groupSpeed);
        return envelope * _sourceAmplitude * Mathf.Exp(-ExtinctionPerSecond * Age) * actionGain * Mathf.Sqrt(_sourceRadius / AlongRadius);
    }

    private float UpdateProfile(float groupSpeed, float depth)
    {
        AlongRadius = Mathf.Sqrt(_sourceRadius * _sourceRadius + _dispersiveSpread * _dispersiveSpread);
        float unbroken = UnbrokenAmplitude(groupSpeed);
        Amplitude = Mathf.Min(unbroken, 0.5f * FiniteDepthWave.BreakerHeightRatio * Mathf.Max(0, depth));
        return unbroken;
    }
}
