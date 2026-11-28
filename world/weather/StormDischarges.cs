using Godot;
using System;

internal readonly record struct LightningStrike(int Number, Vector3 Cloud, Vector3 End, bool ReachesSea,
    float Strength, float SecondStroke, float ThirdStroke, float CloudRadiusKm, float FourthStroke = float.PositiveInfinity)
{
    internal Vector3 SoundOrigin => ReachesSea ? End : Cloud;
}

internal readonly record struct LightningPulse(float Leader, float Core, float Branches, float Cloud, float CloudTravel = 0)
{
    internal LightningPulse Fade(float gain) => this with { Core = Core * gain, Branches = Branches * gain, Cloud = Cloud * gain };
}

// The storm clock schedules discharges. Each visible stroke gets several frames even when the island fast-forwards.
internal sealed class StormDischarges
{
    private enum Phase { Quiet, Discharging, Clearing }
    private readonly Func<Transform3D> _stationFrame;
    private readonly Func<Vector2, float> _meanDepth;
    private readonly Func<Vector2, float> _seaHeight;
    private OpeningStrike? _opening;
    private LightningStrike? _forecast;
    private float _warningSeconds;
    private const float LeaderSeconds = 0.13f;
    private const float ExtinctionSeconds = 1.16f;
    private const float ClearingSeconds = 0.36f;
    private const float MaxVisualStep = 1f / 30f;
    private Random _random = new(47149);
    private double _next;
    private float _age;
    private Phase _phase;
    private LightningPulse _releaseFrom;
    private int _serial;
    private readonly Func<int> _nextSequence;
    internal LightningStrike Strike { get; private set; }
    internal LightningPulse Pulse { get; private set; }
    internal float ReturnAge => _phase == Phase.Discharging ? _age - LeaderSeconds : -1;
    internal float Corona
    {
        get
        {
            if (_forecast is not { ReachesSea: true } strike ||
                strike.End.DistanceSquaredTo(_stationFrame().Origin) >= 300f * 300f) return 0;
            return 1f - Mathf.SmoothStep(0, _warningSeconds, (float)_next);
        }
    }
    internal bool HasActiveStrike => _phase == Phase.Discharging;
    internal bool IsLightingCloud => _phase == Phase.Discharging && Pulse.Cloud > 0;
    internal float ClearingGain => _phase == Phase.Clearing ? 1f - Mathf.SmoothStep(0f, ClearingSeconds, _age) : 0f;

    internal StormDischarges(Func<Transform3D> stationFrame, Func<Vector2, float> meanDepth, Func<Vector2, float> seaHeight, Func<int> nextSequence = null)
    {
        _nextSequence = nextSequence;
        _stationFrame = stationFrame ?? throw new ArgumentNullException(nameof(stationFrame));
        _meanDepth = meanDepth ?? throw new ArgumentNullException(nameof(meanDepth));
        _seaHeight = seaHeight ?? throw new ArgumentNullException(nameof(seaHeight));
        Reset();
    }

    internal void Reseed(int seed, OpeningStrike? opening = null)
    {
        _random = new Random(seed);
        Reset(opening);
    }

    internal void Rebase(Vector3 shift)
    {
        if (Strike.Number != 0) Strike = Translate(Strike, shift);
        if (_forecast is LightningStrike forecast) _forecast = Translate(forecast, shift);
    }

    private static LightningStrike Translate(LightningStrike strike, Vector3 shift) =>
        strike with { Cloud = strike.Cloud + shift, End = strike.End + shift };

    internal void Reset(OpeningStrike? opening = null)
    {
        _opening = opening;
        _forecast = null;
        _warningSeconds = Range(1f, 1.8f);
        _next = opening?.Delay ?? Range(10, 24);
        if (_phase != Phase.Discharging) return;
        _releaseFrom = Pulse;
        _age = 0;
        _phase = Phase.Clearing;
    }

    internal bool Advance(float delta, float frameSeconds, WeatherPreset preset, float charge, Vector2 cellKm, Vector2? shelfTravel = null)
    {
        if (delta < 0 || !float.IsFinite(delta) || frameSeconds < 0 || !float.IsFinite(frameSeconds))
            throw new ArgumentOutOfRangeException(nameof(delta));
        if (shelfTravel.HasValue && !shelfTravel.Value.IsNormalized()) throw new ArgumentException("Shelf travel must be a unit vector.", nameof(shelfTravel));
        if (delta == 0) return false;
        float visualStep = Mathf.Min(delta, Mathf.Min(frameSeconds, MaxVisualStep));
        if (charge > 0) _next -= shelfTravel.HasValue ? delta * charge : delta;
        if (_phase != Phase.Quiet)
        {
            AdvanceEnvelope(visualStep);
            return false;
        }
        if (charge <= 0) { _forecast = null; return false; }
        if (_next <= _warningSeconds) _forecast ??= shelfTravel is Vector2 normal ? PlaceShelf(charge, cellKm, normal) : Place(preset, charge, cellKm);
        if (_next > 0) return false;
        Strike = _forecast.Value with { Number = _nextSequence?.Invoke() ?? ++_serial };
        _forecast = null;
        _warningSeconds = Range(1f, 1.8f);
        _age = Mathf.Min((float)-_next, visualStep);
        _next = shelfTravel.HasValue ? Range(12, 27) : preset == WeatherPreset.Supercell ? Range(7, 15) : Range(10, 24);
        _opening = null;
        _phase = Phase.Discharging;
        Pulse = Sample(_age);
        return true;
    }

    private void AdvanceEnvelope(float step)
    {
        _age += step;
        float duration = _phase == Phase.Clearing ? ClearingSeconds : ExtinctionSeconds;
        if (_age >= duration)
        {
            Pulse = default;
            _phase = Phase.Quiet;
            return;
        }
        Pulse = _phase == Phase.Clearing
            ? _releaseFrom.Fade(ClearingGain)
            : Sample(_age, step);
    }

    private LightningStrike PlaceShelf(float charge, Vector2 centerKm, Vector2 travel)
    {
        var normal = new Vector3(travel.X, 0f, travel.Y);
        var tangent = new Vector3(-travel.Y, 0f, travel.X) * (_random.Next(2) == 0 ? -1f : 1f);
        var center = new Vector3(centerKm.X * 1000f, _stationFrame().Origin.Y, centerKm.Y * 1000f);
        float lateral = Mathf.Lerp(180f, 3200f, Mathf.Pow(Range(0f, 1f), 1.45f));
        var cloud = center + tangent * lateral + normal * Range(-520f, 360f) + Vector3.Up * Range(540f, 2100f);
        var end = cloud + tangent.Rotated(Vector3.Up, Range(-0.40f, 0.40f)) * Range(600f, 1600f);
        float second = Range(0.18f, 0.33f);
        float third = _random.NextDouble() < 0.45f ? second + Range(0.14f, 0.27f) : float.PositiveInfinity;
        return new(0, cloud, end, false, Range(0.75f, 1.10f) * charge, second, third, Range(1.1f, 2.5f));
    }

    private LightningStrike Place(WeatherPreset preset, float charge, Vector2 cellKm)
    {
        bool cell = preset is WeatherPreset.Thundershower or WeatherPreset.Supercell;
        bool surface = _opening?.Terminal == LightningTerminal.Sea ||
            (_opening == null && _random.NextDouble() < (cell ? 0.42 : 0.76));
        var angles = _opening?.Bearings ?? new Vector2(-Mathf.Pi, Mathf.Pi);
        float angle = Range(angles.X, angles.Y);
        var bearing = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        var xz = StrikePosition(preset, cellKm, bearing, cell);
        bool ground = surface && _meanDepth(xz) > 0;
        float glowRadius = preset == WeatherPreset.Supercell ? 7f : cell ? 1.4f : 0.62f;
        float baseY = _stationFrame().Origin.Y + (cell ? CloudWind.ShowerBaseKm * 1000f : Range(670, 880));
        float cloudY = ground ? baseY : baseY + Range(380, preset == WeatherPreset.Supercell ? 3300 : 1400);
        var cloud = new Vector3(xz.X + Range(-100, 100), cloudY, xz.Y + Range(-100, 100));
        var end = ground ? new Vector3(xz.X, _seaHeight(xz), xz.Y)
            : cloud + new Vector3(bearing.X, 0.24f, bearing.Y) * (glowRadius * 900f);
        float second = ground ? Range(0.072f, 0.09f) : Range(0.19f, 0.29f);
        float third = _random.NextDouble() < 0.55 ? second + (ground ? Range(0.065f, 0.081f) : Range(0.16f, 0.24f)) : float.PositiveInfinity;
        float fourth = ground && float.IsFinite(third) && _random.NextDouble() < 0.35
            ? third + Range(0.055f, 0.065f) : float.PositiveInfinity;
        return new(0, cloud, end, ground, Range(0.84f, 1.14f) * charge, second, third, glowRadius, fourth);
    }

    private Vector2 StrikePosition(WeatherPreset preset, Vector2 cellKm, Vector2 bearing, bool cell)
    {
        var distances = _opening?.Distances ?? (preset == WeatherPreset.Supercell ? new Vector2(1100, 5400) :
            cell ? new Vector2(220, 1150) : new Vector2(170, 1450));
        var offset = bearing * Range(distances.X, distances.Y);
        if (cell) return cellKm * 1000 + offset;
        var world = _stationFrame() * new Vector3(offset.X, 0, offset.Y);
        return new Vector2(world.X, world.Z);
    }

    private LightningPulse Sample(float age, float interval = 0)
    {
        float t = age - LeaderSeconds;
        float attack = Strike.ReachesSea ? 0.018f : 0.14f;
        float decay = Strike.ReachesSea ? 0.014f : 0.045f;
        float first = Stroke(t, attack, decay, interval);
        float later = 0.85f * Stroke(t - Strike.SecondStroke, attack, decay, interval)
            + 0.65f * Stroke(t - Strike.ThirdStroke, attack, decay, interval)
            + 0.53f * Stroke(t - Strike.FourthStroke, attack, decay, interval);
        float leader = Mathf.SmoothStep(0f, LeaderSeconds, age);
        float pilot = 0.045f * leader * (1f - Mathf.SmoothStep(0f, 0.14f, t));
        float afterglow = Stroke(t, 0.15f, 0.14f);
        float strength = Strike.Strength * (1f - Mathf.SmoothStep(0.82f, ExtinctionSeconds, age));
        float travel = Strike.ReachesSea ? 0f : Mathf.SmoothStep(0, Strike.SecondStroke + 0.06f, t);
        return new(leader, strength * (first + later + pilot + 0.025f * afterglow),
            strength * (first + 0.16f * later + pilot), strength * (0.72f * (first + later) + 0.26f * afterglow + pilot), travel);
    }

    private static float Stroke(float age, float attack, float decay, float interval = 0)
    {
        if (age <= 0) return 0;
        if (age < attack) return Mathf.SmoothStep(0, attack, age);
        // Preserve a brief peak that falls between two rendered frames.
        if (age - interval < attack) return 1;
        float elapsed = (age - attack) / decay;
        return (1f + elapsed) * Mathf.Exp(-elapsed);
    }

    private float Range(float min, float max) => Mathf.Lerp(min, max, _random.NextSingle());
}
