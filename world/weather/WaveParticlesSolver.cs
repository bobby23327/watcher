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
    public CoastalBathymetry Bed { get; private set; }
    public WaveParticlesField Field = new WaveParticlesField();
    private Godot.Collections.Array<WaveParticlesRay> _rays = new();
    private RandomNumberGenerator _rng = new RandomNumberGenerator();
    private Vector2 _initialHeading;

    public void Start(Vector2 windDirection)
    {
        if (!(windDirection.IsFinite() && windDirection.LengthSquared() > 0.0f))
            throw new InvalidOperationException("Wave particles require a wind direction.");
        Bed = new CoastalBathymetry();
        Field.SurveyWetCells(Bed);
        _rng.Seed = (ulong)FieldSeed;
        var wind = windDirection.Normalized();
        _initialHeading = wind;
        _rays.Clear();
        for (int slot = 0; slot < StormCount; slot++)
        {
            var ray = new WaveParticlesRay();
            if (slot < FairCount)
            {
                ray.Spawn(wind, 0.0f, _rng, WaveParticlesRay.Birth.EstablishedSea, Bed);
            }
            _rays.Add(ray);
        }
        Field.Rasterize(_rays);
        Field.PublishSnapshot();
        PrepareStep(Vector2.Zero, Population.Continue);
        Field.PublishSnapshot();
    }

    public void PrepareStep(Vector2 weather, Population population) => PrepareSteps(weather, population, _initialHeading, 1.0f, 1);

    internal void PrepareSteps(Vector2 weather, Population population, Vector2 heading, float windGain, int steps)
    {
        for (int i = 0; i < steps; i++)
            AdvanceRays(weather, i == 0 ? population : Population.Continue, heading, windGain);
        Field.Rasterize(_rays);
    }

    private void AdvanceRays(Vector2 weather, Population population, Vector2 heading, float windGain)
    {
        var target = Mathf.RoundToInt(Mathf.Lerp(FairCount, StormCount, weather.X) * (1.0f - weather.Y));
        for (int slot = 0; slot < _rays.Count; slot++)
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
                ray.Spawn(heading, weather.X, _rng, WaveParticlesRay.Birth.NewWindWave, Bed, windGain);
            }
            ray.Advance(StepSeconds, Bed);
        }
    }
}
