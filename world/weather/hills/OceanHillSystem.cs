using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class OceanHillSystem
{
    internal const int Resolution = 512, SnapshotHz = 12, MaximumLocalEvents = 4;
    internal const float DomainMeters = 2048f, CellMeters = DomainMeters / Resolution;
    internal const string DefaultConfigPath = "res://world/weather/hills/offshore_hills.tres";

    private OceanHillConfig _config;
    private Birth[] _births;
    private readonly List<OceanHillEvent> _events = new();
    private float _driftSpeed, _breathSpeed, _rateEpoch;
    private double _driftAtEpoch, _breathAtEpoch;
    internal OceanHillSnapshot Previous { get; private set; }
    internal OceanHillSnapshot Next { get; private set; }
    internal float Blend { get; private set; }
    internal float MaximumAbsoluteHeight => Mathf.Max(Previous.MaximumAbsoluteHeight, Next.MaximumAbsoluteHeight);

    internal OceanHillSystem(OceanHillConfig config) => Reconfigure(config, 0);

    internal void Reconfigure(OceanHillConfig config, float waveSeconds)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();
        CheckClock(waveSeconds);
        _driftAtEpoch = DriftAt(waveSeconds);
        _breathAtEpoch = BreathAt(waveSeconds);
        _rateEpoch = waveSeconds;
        _driftSpeed = config.DriftSpeedScale;
        _breathSpeed = config.BreathSpeedScale;
        _config = config;
        _births = Generate(config);
        Republish(waveSeconds);
    }

    internal void Update(float waveSeconds)
    {
        CheckClock(waveSeconds);
        double ticks = (double)waveSeconds * SnapshotHz;
        int tick = (int)ticks;
        if (Previous == null || Previous.Tick != tick)
        {
            Previous = Next?.Tick == tick ? Next : MakeSnapshot(tick);
            Next = MakeSnapshot(tick + 1);
        }
        Blend = (float)(ticks - tick);
    }

    private void Republish(float waveSeconds)
    {
        Previous = Next = null;
        Update(waveSeconds);
    }

    internal Vector4 SampleMacroHeightAndGradient(Vector2 chart) => SamplePair(chart, Previous, Next, Blend);

    internal Vector4 SampleAt(Vector2 chart, float waveSeconds)
    {
        CheckClock(waveSeconds);
        double ticks = (double)waveSeconds * SnapshotHz;
        int tick = (int)ticks;
        if (Previous.Tick == tick) return SamplePair(chart, Previous, Next, (float)(ticks - tick));
        return SamplePair(chart, MakeSnapshot(tick), MakeSnapshot(tick + 1), (float)(ticks - tick));
    }

    private static Vector4 SamplePair(Vector2 chart, OceanHillSnapshot a, OceanHillSnapshot b, float mix)
    {
        var result = a.SampleBase(chart).Lerp(b.SampleBase(chart), mix);
        if ((a.LocalEventCount | b.LocalEventCount) == 0) return result;
        var offset = a.LocalContribution(chart).Lerp(b.LocalContribution(chart), mix);
        if (offset == Vector3.Zero) return result;
        result += new Vector4(offset.X, offset.Y, offset.Z, 0f);
        result.W = OceanHillSnapshot.Crest(result.X);
        return result;
    }

    private static void CheckClock(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0 || (double)seconds * SnapshotHz >= int.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(seconds));
    }

    private double DriftAt(double seconds) => _driftAtEpoch + (seconds - _rateEpoch) * _driftSpeed;
    private double BreathAt(double seconds) => _breathAtEpoch + (seconds - _rateEpoch) * _breathSpeed;

    internal OceanHillPhase CapturePhase(float waveSeconds)
    {
        CheckClock(waveSeconds);
        return new(DriftAt(waveSeconds), BreathAt(waveSeconds));
    }

    internal void RestorePhase(OceanHillPhase phase, float waveSeconds)
    {
        CheckClock(waveSeconds);
        phase.Validate();
        _driftAtEpoch = phase.Drift;
        _breathAtEpoch = phase.Breath;
        _rateEpoch = waveSeconds;
        Republish(waveSeconds);
    }

    private OceanHillSnapshot MakeSnapshot(int tick)
    {
        double time = tick / (double)SnapshotHz;
        var entities = new OceanHillEntity[_births.Length];
        var field = OceanHillSnapshot.WarpParameters(_config.DomainWarpStrength, time);
        double drift = DriftAt(time), breath = BreathAt(time);
        for (int i = 0; i < entities.Length; i++) entities[i] = Resident(_births[i], drift, breath);
        float slopeBudget = Mathf.Tan(Mathf.DegToRad(_config.StormSlopeLimitDegrees)) / OceanHillSnapshot.MaximumWarpStretch(field.X);
        LimitOverlaps(entities, slopeBudget);
        foreach (var entity in entities) field.W += entity.MeanOverTile();
        var local = LocalEntities(time, field);
        LimitLocalEvents(entities, local, slopeBudget);
        return new(tick, field, entities, local);
    }

    private OceanHillEntity Resident(Birth birth, double drift, double breath)
    {
        var v = birth.Velocity;
        var p = new Vector2(Wrap(birth.Center.X + v.X * drift), Wrap(birth.Center.Y + v.Y * drift));
        float pulse = (float)Math.Sin(Math.Tau * breath / birth.Shape.Period + birth.BreathPhase);
        return Pack(birth, p, 0.55f + 0.45f * pulse, _driftSpeed);
    }

    internal static float Wrap(double x) => (float)(x - DomainMeters * Math.Floor(x / DomainMeters));
    internal static Vector2 NearestImage(Vector2 d) => new(
        d.X - DomainMeters * Mathf.Floor(d.X / DomainMeters + 0.5f),
        d.Y - DomainMeters * Mathf.Floor(d.Y / DomainMeters + 0.5f));

    private static OceanHillEntity Pack(Birth birth, Vector2 p, float pulse, float driftScale)
    {
        var shape = birth.Shape;
        return new(new(p.X, p.Y, 1f / shape.Major, 1f / shape.Minor),
            new(birth.Axis.X, birth.Axis.Y, shape.Amplitude * pulse, shape.Sharpness),
            new(shape.Major * 1.25f, (int)birth.Type, birth.Velocity.X * driftScale, birth.Velocity.Y * driftScale));
    }
}
