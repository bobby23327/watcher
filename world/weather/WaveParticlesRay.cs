using Godot;

[Tool]
public partial class WaveParticlesRay : RefCounted
{
    public enum Birth
    {
        NewWindWave,
        EstablishedSea,
    }

    public const float Gravity = 9.81f;
    public const float ShoalWidthM = 26.0f;
    public const float ShallowPhaseRatio = 0.52f;
    public const float ShallowGroupRatio = 0.7f;
    public const float DeepGroupRatio = 0.5f;
    public const float CoastNormalStepM = 0.6f;
    public const float RockClearanceM = 0.6f;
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
    public float WaveNumber = 0.0f;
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

    public void Spawn(Vector2 wind, float squall, RandomNumberGenerator rng, Birth birth)
    {
        var startRadius = Mathf.Sqrt(Mathf.Lerp(Mathf.Pow(SpawnRadius.X, 2), Mathf.Pow(SpawnRadius.Y, 2), rng.Randf()));
        Center = Vector2.FromAngle(rng.Randf() * Mathf.Tau) * startRadius;
        if (WaveParticlesCoast.DistanceM(Center) < RockClearanceM)
        {
            Center = -Center;
        }
        var spread = Mathf.Lerp(DirectionSpread.X, DirectionSpread.Y, squall);
        Heading = wind.Rotated(rng.RandfRange(-spread, spread));
        var lengths = FairLengthM.Lerp(StormLengthM, squall);
        var wavelength = rng.RandfRange(lengths.X, lengths.Y);
        _deepK = Mathf.Tau / wavelength;
        _deepSpeed = Mathf.Sqrt(Gravity / _deepK);
        var sourcePhase = _deepK * Center.Dot(Heading);
        Phases = (Vector3.One * (rng.Randf() * Mathf.Tau) + sourcePhase * (SpectralKRatios - Vector3.One)).PosMod(Mathf.Tau);
        _sourceRadius = wavelength * rng.RandfRange(AlongRadiusInWaves.X, AlongRadiusInWaves.Y);
        CrestRadius = wavelength * rng.RandfRange(CrestRadiusInWaves.X, CrestRadiusInWaves.Y);
        _sourceAmplitude = rng.RandfRange(0.58f, 1.18f);
        Lifetime = rng.RandfRange(LifetimeSeconds.X, LifetimeSeconds.Y);
        Age = birth == Birth.EstablishedSea ? rng.RandfRange(BirthSeconds, Lifetime - FadeSeconds) : 0.0f;
        var depth = Mathf.SmoothStep(0.0f, ShoalWidthM, WaveParticlesCoast.DistanceM(Center));
        _dispersiveSpread = _deepSpeed * DeepGroupRatio * GroupSpeedSpread * depth * Age;
        UpdateProfile(depth);
    }

    public void Advance(float seconds)
    {
        Age += seconds;
        var coast = WaveParticlesCoast.DistanceM(Center);
        var depth = Mathf.SmoothStep(0.0f, ShoalWidthM, coast);
        var velocityRatio = Mathf.Lerp(ShallowPhaseRatio, 1.0f, depth);
        var groupRatio = Mathf.Lerp(ShallowGroupRatio, DeepGroupRatio, depth);
        var phaseSpeed = _deepSpeed * velocityRatio;
        if (coast < ShoalWidthM)
        {
            Refract(coast, groupRatio, seconds);
        }
        var groupDistance = phaseSpeed * groupRatio * seconds;
        var next = Center + Heading * groupDistance;
        if (coast < RockClearanceM + _deepSpeed * seconds)
        {
            next = ReflectAtRock(next);
        }
        Center = next;
        // Each frequency travels through the same moving envelope at its own intrinsic rate minus k·cg.
        Phases = (Phases + _deepK * _deepSpeed * seconds * (SpectralFrequencyRatios - groupRatio * SpectralKRatios)).PosMod(Mathf.Tau);
        _dispersiveSpread += groupDistance * GroupSpeedSpread * depth;
        UpdateProfile(depth);
    }

    private void Refract(float coast, float groupRatio, float seconds)
    {
        var depth = Mathf.Clamp(coast / ShoalWidthM, 0.0f, 1.0f);
        var speedGradient = _deepSpeed * (1.0f - ShallowPhaseRatio) * 6.0f * depth * (1.0f - depth) / ShoalWidthM;
        var coastGradient = CoastGradient(Center);
        var across = coastGradient - Heading * Heading.Dot(coastGradient);
        Heading = (Heading - across * (speedGradient * groupRatio * seconds)).Normalized();
    }

    private Vector2 ReflectAtRock(Vector2 next)
    {
        var distance = WaveParticlesCoast.DistanceM(next);
        if (distance >= RockClearanceM)
            return next;
        var normal = CoastGradient(next).Normalized();
        if (Heading.Dot(normal) < 0.0f)
        {
            Heading = Heading.Bounce(normal).Normalized();
            _sourceAmplitude *= ReflectedAmplitude;
        }
        return next + normal * (RockClearanceM - distance);
    }

    private void UpdateProfile(float depth)
    {
        WaveNumber = _deepK / Mathf.Lerp(ShallowPhaseRatio, 1.0f, depth);
        AlongRadius = Mathf.Sqrt(_sourceRadius * _sourceRadius + _dispersiveSpread * _dispersiveSpread);
        var envelope = Mathf.SmoothStep(0.0f, BirthSeconds, Age) * Mathf.SmoothStep(0.0f, FadeSeconds, Lifetime - Age);
        Amplitude = envelope * _sourceAmplitude * Mathf.Exp(-ExtinctionPerSecond * Age) * Mathf.Lerp(1.18f, 1.0f, depth);
        Amplitude *= Mathf.Sqrt(_sourceRadius / AlongRadius);
    }

    private static Vector2 CoastGradient(Vector2 p)
    {
        var dx = Vector2.Right * CoastNormalStepM;
        var dz = Vector2.Down * CoastNormalStepM;
        return new Vector2(WaveParticlesCoast.DistanceM(p + dx) - WaveParticlesCoast.DistanceM(p - dx), WaveParticlesCoast.DistanceM(p + dz) - WaveParticlesCoast.DistanceM(p - dz)) / (2.0f * CoastNormalStepM);
    }
}
