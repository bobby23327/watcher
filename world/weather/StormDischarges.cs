using Godot;
using System;

internal readonly record struct LightningStrike(int Number, Vector3 Cloud, Vector3 End, bool ReachesSea,
    float Strength, float SecondStroke, float ThirdStroke, float CloudRadiusKm)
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
    private const float FirstStrikeSeconds = 4.5f;
    private const float LeaderSeconds = 0.13f;
    private const float ExtinctionSeconds = 1.16f;
    private const float ClearingSeconds = 0.36f;
    private const float MaxVisualStep = 1f / 30f;
    private Random _random = new(47149);
    private double _next = FirstStrikeSeconds;
    private float _age;
    private Phase _phase;
    private LightningPulse _releaseFrom;
    private int _serial;
    private bool _first = true;
    internal LightningStrike Strike { get; private set; }
    internal LightningPulse Pulse { get; private set; }
    internal bool IsLightingCloud => _phase == Phase.Discharging && Pulse.Cloud > 0;
    internal float ClearingGain => _phase == Phase.Clearing ? 1f - Mathf.SmoothStep(0f, ClearingSeconds, _age) : 0f;

    internal void Reseed(int seed)
    {
        _random = new Random(seed);
        Reset();
    }

    internal void Reset()
    {
        _first = true;
        _next = FirstStrikeSeconds;
        if (_phase != Phase.Discharging) return;
        _releaseFrom = Pulse;
        _age = 0;
        _phase = Phase.Clearing;
    }

    internal bool Advance(float delta, float frameSeconds, WeatherPreset preset, float charge, Vector2 cellKm, Func<Vector2, float> seaHeight)
    {
        if (delta < 0 || !float.IsFinite(delta) || frameSeconds < 0 || !float.IsFinite(frameSeconds))
            throw new ArgumentOutOfRangeException(nameof(delta));
        if (delta == 0) return false;
        float visualStep = Mathf.Min(delta, Mathf.Min(frameSeconds, MaxVisualStep));
        if (charge > 0) _next -= delta;
        if (_phase != Phase.Quiet)
        {
            AdvanceEnvelope(visualStep);
            return false;
        }
        if (charge <= 0 || _next > 0) return false;
        Strike = Place(preset, charge, cellKm, seaHeight);
        _age = Mathf.Min((float)-_next, visualStep);
        _next = preset == WeatherPreset.Supercell ? Range(7, 15) : Range(10, 24);
        _first = false;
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
            : Sample(_age);
    }

    private LightningStrike Place(WeatherPreset preset, float charge, Vector2 cellKm, Func<Vector2, float> seaHeight)
    {
        bool cell = preset is WeatherPreset.Thundershower or WeatherPreset.Supercell;
        bool ground = _first ? !cell : _random.NextDouble() < (cell ? 0.42 : 0.76);
        float angle = !cell && _first ? Range(0.31f, 0.63f) : Range(-Mathf.Pi, Mathf.Pi);
        var bearing = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        float radius = preset == WeatherPreset.Supercell ? Range(1100, 5400) : Range(220, 1150);
        var xz = cell ? cellKm * 1000 + bearing * radius : bearing * (_first ? Range(280, 430) : Range(170, 1450));
        // Keep ground terminals clear of both islands when a compact cell passes over the station.
        if (ground && xz.Length() < 165f) xz = (xz.LengthSquared() > 0 ? xz.Normalized() : bearing) * 165f;
        float glowRadius = preset == WeatherPreset.Supercell ? 7f : cell ? 1.4f : 0.62f;
        float baseY = cell ? CloudWind.ShowerBaseKm * 1000f : Range(670, 880);
        float cloudY = ground ? baseY : baseY + Range(380, preset == WeatherPreset.Supercell ? 3300 : 1400);
        var cloud = new Vector3(xz.X + Range(-100, 100), cloudY, xz.Y + Range(-100, 100));
        var end = ground ? new Vector3(xz.X, seaHeight(xz), xz.Y)
            : cloud + new Vector3(bearing.X, 0.24f, bearing.Y) * (glowRadius * 900f);
        float second = Range(0.19f, 0.29f);
        float third = _random.NextDouble() < 0.45 ? second + Range(0.16f, 0.24f) : float.PositiveInfinity;
        return new(++_serial, cloud, end, ground, Range(0.84f, 1.14f) * charge, second, third, glowRadius);
    }

    private LightningPulse Sample(float age)
    {
        float t = age - LeaderSeconds;
        float first = Stroke(t, 0.14f, 0.045f);
        float later = 0.75f * Stroke(t - Strike.SecondStroke, 0.12f, 0.053f)
            + 0.46f * Stroke(t - Strike.ThirdStroke, 0.12f, 0.052f);
        float leader = Mathf.SmoothStep(0f, LeaderSeconds, age);
        float pilot = 0.045f * leader * (1f - Mathf.SmoothStep(0f, 0.14f, t));
        float afterglow = Stroke(t, 0.15f, 0.14f);
        float strength = Strike.Strength * (1f - Mathf.SmoothStep(0.82f, ExtinctionSeconds, age));
        float travel = Strike.ReachesSea ? 0f : Mathf.SmoothStep(0, Strike.SecondStroke + 0.06f, t);
        return new(leader, strength * (first + later + pilot + 0.025f * afterglow),
            strength * (first + 0.16f * later + pilot), strength * (0.72f * (first + later) + 0.26f * afterglow + pilot), travel);
    }

    private static float Stroke(float age, float attack, float decay)
    {
        if (age <= 0) return 0;
        if (age < attack) return Mathf.SmoothStep(0, attack, age);
        float elapsed = (age - attack) / decay;
        return (1f + elapsed) * Mathf.Exp(-elapsed);
    }

    private float Range(float min, float max) => Mathf.Lerp(min, max, _random.NextSingle());
}
