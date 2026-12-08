using Godot;
using System;

[Tool]
public partial class WaveParticlesSolver : RefCounted
{
    public enum Population
    {
        Continue,
        ReformAfterCalm,
    }

    public const int FieldSeed = 41279;
    public const int FairCount = 48;
    public const int StormCount = 72;
    public const float StepSeconds = 1.0f / 12.0f;
    private const float BreakerResponseSeconds = 2.5f;
    public CoastalBathymetry Bed { get; private set; }
    public WaveParticlesField Field = new WaveParticlesField();
    private readonly WaveParticlesRay[] _rays = new WaveParticlesRay[StormCount];
    private readonly RandomNumberGenerator _rng = new();
    private Vector2 _initialHeading;
    private float _offshoreRiseMeters;
    private double _breakerSeconds;
    private float _breakerForcing;
    private WaveBarrierSegments _breakerBarriers = WaveBarrierSegments.Empty;

    internal void Start(Vector2 windDirection, CoastalBathymetry bed, float offshoreRiseMeters = 0)
    {
        if (!(windDirection.IsFinite() && windDirection.LengthSquared() > 0.0f))
            throw new InvalidOperationException("Wave particles require a wind direction.");
        Bed = bed ?? throw new ArgumentNullException(nameof(bed));
        _offshoreRiseMeters = offshoreRiseMeters;
        _breakerSeconds = 0;
        _breakerForcing = 1;
        Field.SurveyWetCells(Bed, offshoreRiseMeters);
        _breakerBarriers = WaveBarrierSegments.Empty;
        Field.SurveyBreakers(Bed, offshoreRiseMeters, _breakerBarriers);
        _initialHeading = windDirection.Normalized();
        SeedOffshorePackets(offshoreRiseMeters);
        Field.RasterizePackets(_rays);
        Field.AddShoreBreakers(_breakerSeconds, 0, _breakerForcing, _initialHeading);
        Field.MeasureStagingEnvelope();
        Field.PublishSnapshot();
        PrepareStep(Vector2.Zero, Population.Continue);
        Field.PublishSnapshot();
    }

    private void SeedOffshorePackets(float offshoreRiseMeters)
    {
        _rng.Seed = (ulong)FieldSeed;
        for (int slot = 0; slot < _rays.Length; slot++)
        {
            var ray = new WaveParticlesRay();
            if (slot < FairCount)
            {
                ray.Spawn(_initialHeading, 0.0f, _rng, WaveParticlesRay.Birth.EstablishedSea, Bed, offshoreRiseMeters: offshoreRiseMeters);
            }
            _rays[slot] = ray;
        }
    }

    public void PrepareStep(Vector2 weather, Population population) => PrepareSteps(weather, population, _initialHeading, 1.0f, 1, _offshoreRiseMeters);

    internal void PrepareSteps(Vector2 weather, Population population, Vector2 heading, float windGain, int steps, float offshoreRiseMeters) =>
        PrepareSteps(weather, population, heading, windGain, steps, offshoreRiseMeters, WaveBarrierSegments.Empty);

    internal void PrepareSteps(Vector2 weather, Population population, Vector2 heading, float windGain, int steps,
        float offshoreRiseMeters, WaveBarrierSegments barriers, float tideLevel = 0f)
    {
        UpdateShoreSurvey(offshoreRiseMeters, barriers);
        for (int i = 0; i < steps; i++)
            AdvanceRays(weather, i == 0 ? population : Population.Continue, heading, windGain, barriers);
        Field.RasterizePackets(_rays);
        if (population == Population.ReformAfterCalm) _breakerForcing = 0;
        float elapsed = steps * StepSeconds;
        _breakerSeconds += elapsed;
        _breakerForcing = Mathf.Lerp(windGain, _breakerForcing, Mathf.Exp(-elapsed / BreakerResponseSeconds));
        Field.AddShoreBreakers(_breakerSeconds, tideLevel, _breakerForcing, heading);
        Field.MeasureStagingEnvelope();
    }

    private void UpdateShoreSurvey(float rise, WaveBarrierSegments barriers)
    {
        if (_offshoreRiseMeters == rise && _breakerBarriers == barriers) return;
        if (_offshoreRiseMeters != rise) Field.SurveyWetCells(Bed, rise);
        Field.SurveyBreakers(Bed, rise, barriers);
        _offshoreRiseMeters = rise;
        _breakerBarriers = barriers;
    }

    private void AdvanceRays(Vector2 weather, Population population, Vector2 heading, float windGain, WaveBarrierSegments barriers)
    {
        var target = Mathf.RoundToInt(Mathf.Lerp(FairCount, StormCount, weather.X) * (1.0f - weather.Y));
        for (int slot = 0; slot < _rays.Length; slot++)
        {
            var ray = _rays[slot];
            var limit = WaveParticlesField.HalfDomainM + Mathf.Max(ray.AlongRadius, ray.CrestRadius);
            if (population == Population.ReformAfterCalm || Mathf.Max(Mathf.Abs(ray.Center.X), Mathf.Abs(ray.Center.Y)) > limit)
            {
                ray.Age = ray.Lifetime;
            }
            if (ray.Age >= ray.Lifetime)
            {
                if (slot >= target || windGain == 0.0f)
                    continue;
                ray.Spawn(heading, weather.X, _rng, WaveParticlesRay.Birth.NewWindWave, Bed, windGain, _offshoreRiseMeters);
            }
            ray.AdvanceWithBarriers(StepSeconds, Bed, _offshoreRiseMeters, barriers);
        }
    }
}
