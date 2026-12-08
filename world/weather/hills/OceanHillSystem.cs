using Godot;
using System;
using System.Collections.Generic;
using System.Threading;

internal sealed partial class OceanHillSystem
{
    internal const int Resolution = 512, SnapshotHz = 12, MaximumLocalEvents = 4;
    internal const float DomainMeters = 2048f, CellMeters = DomainMeters / Resolution;
    internal const string DefaultConfigPath = "res://world/weather/hills/offshore_hills.tres";

    private OceanHillConfig _config;
    private Birth[] _births;
    private RollingBirth[] _rollingBirths;
    private readonly List<OceanHillEvent> _events = new();
    private float _driftSpeed, _breathSpeed;
    private double _driftAtEpoch, _breathAtEpoch, _rateEpoch;
    private sealed class SnapshotPair(OceanHillSnapshot previous, OceanHillSnapshot next, float blend)
    {
        internal readonly OceanHillSnapshot Previous = previous, Next = next;
        internal float Blend = blend;
    }

    private SnapshotPair _published;
    internal OceanHillSnapshot Previous => Volatile.Read(ref _published).Previous;
    internal OceanHillSnapshot Next => Volatile.Read(ref _published).Next;
    internal float Blend
    {
        get
        {
            var pair = Volatile.Read(ref _published);
            return Volatile.Read(ref pair.Blend);
        }
    }
    internal float MaximumAbsoluteHeight
    {
        get
        {
            var pair = Volatile.Read(ref _published);
            return Mathf.Max(pair.Previous.MaximumAbsoluteHeight, pair.Next.MaximumAbsoluteHeight);
        }
    }
    internal float MaximumDepression
    {
        get
        {
            var pair = Volatile.Read(ref _published);
            return Mathf.Max(pair.Previous.MaximumDepression, pair.Next.MaximumDepression);
        }
    }

    internal float MaximumDepressionInChartRect(Rect2 chartRect)
    {
        var pair = Volatile.Read(ref _published);
        return Mathf.Max(pair.Previous.MaximumDepressionInChartRect(chartRect),
            pair.Next.MaximumDepressionInChartRect(chartRect));
    }

    internal OceanHillSystem(OceanHillConfig config) => Reconfigure(config, 0);

    internal void Reconfigure(OceanHillConfig config, double waveSeconds)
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
        _rollingBirths = GenerateRolling(config);
        Republish(waveSeconds);
    }

    internal void Update(double waveSeconds) => Publish(waveSeconds, force: false);

    private void Republish(double waveSeconds) => Publish(waveSeconds, force: true);

    private void Publish(double waveSeconds, bool force)
    {
        CheckClock(waveSeconds);
        double ticks = waveSeconds * SnapshotHz;
        int tick = (int)ticks;
        float blend = (float)(ticks - tick);
        var current = Volatile.Read(ref _published);
        if (!force && current?.Previous.Tick == tick)
        {
            Volatile.Write(ref current.Blend, blend);
            return;
        }
        var previous = !force && current?.Next.Tick == tick ? current.Next : MakeSnapshot(tick);
        Volatile.Write(ref _published, new SnapshotPair(previous, MakeSnapshot(tick + 1), blend));
    }

    internal Vector4 SampleMacroHeightAndGradient(Vector2 chart)
    {
        var pair = Volatile.Read(ref _published);
        return SamplePair(chart, pair.Previous, pair.Next, Volatile.Read(ref pair.Blend));
    }

    internal Vector4 SampleAt(Vector2 chart, double waveSeconds)
    {
        CheckClock(waveSeconds);
        double ticks = waveSeconds * SnapshotHz;
        int tick = (int)ticks;
        var pair = Volatile.Read(ref _published);
        if (pair.Previous.Tick == tick) return SamplePair(chart, pair.Previous, pair.Next, (float)(ticks - tick));
        return SamplePair(chart, MakeSnapshot(tick), MakeSnapshot(tick + 1), (float)(ticks - tick));
    }

    private static Vector4 SamplePair(Vector2 chart, OceanHillSnapshot a, OceanHillSnapshot b, float mix)
    {
        var result = a.SampleBaseField(chart).Lerp(b.SampleBaseField(chart), mix);
        if ((a.LocalEventCount | b.LocalEventCount) != 0)
            result += a.LocalContribution(chart).Lerp(b.LocalContribution(chart), mix);
        return new(result.X, result.Y, result.Z, OceanHillSnapshot.Crest(result.X));
    }

    private static void CheckClock(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0 || seconds * SnapshotHz >= int.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(seconds));
    }

    private double DriftAt(double seconds) => _driftAtEpoch + (seconds - _rateEpoch) * _driftSpeed;
    private double BreathAt(double seconds) => _breathAtEpoch + (seconds - _rateEpoch) * _breathSpeed;

    internal OceanHillPhase CapturePhase(double waveSeconds)
    {
        CheckClock(waveSeconds);
        return new(DriftAt(waveSeconds), BreathAt(waveSeconds));
    }

    internal void RestorePhase(OceanHillPhase phase, double waveSeconds)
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
        var rolling = new Vector4[_rollingBirths.Length];
        var field = OceanHillSnapshot.WarpParameters(_config.DomainWarpStrength, time);
        double drift = DriftAt(time), breath = BreathAt(time);
        for (int i = 0; i < entities.Length; i++) entities[i] = Resident(_births[i], drift, breath);
        for (int i = 0; i < rolling.Length; i++) rolling[i] = ResidentRolling(_rollingBirths[i], drift, breath);
        float slopeBudget = _config.MaximumSlope / OceanHillSnapshot.MaximumWarpStretch(field.X);
        float rollingBound = LimitRollingWaves(rolling, slopeBudget * RollingSlopeShare);
        float eventBudget = Mathf.Max(0f, slopeBudget - rollingBound);
        Span<ulong> adjacency = stackalloc ulong[entities.Length];
        LimitOverlaps(entities, eventBudget * ResidentSlopeShare, adjacency);
        foreach (var entity in entities) field.W += entity.MeanOverTile();
        var local = LocalEntities(time, field);
        LimitLocalEvents(entities, adjacency, local, eventBudget);
        return new(tick, field, entities, local, rolling);
    }

    private static Vector4 ResidentRolling(RollingBirth birth, double drift, double breath)
    {
        float pulse = (float)Math.Sin(Math.Tau * breath / birth.BreathPeriod + birth.BreathPhase);
        float amplitude = birth.BaseAmplitude * Mathf.Lerp(RollingBreathFloor, 1f, 0.5f + 0.5f * pulse);
        float phase = (float)Math.IEEERemainder(birth.InitialPhase - birth.DriftOmega * drift, Math.Tau);
        return new(birth.WaveVector.X, birth.WaveVector.Y, amplitude, phase);
    }

    private OceanHillEntity Resident(Birth birth, double drift, double breath)
    {
        var v = birth.Velocity;
        var p = new Vector2(Wrap(birth.Center.X + v.X * drift), Wrap(birth.Center.Y + v.Y * drift));
        float pulse = (float)Math.Sin(Math.Tau * breath / birth.Shape.Period + birth.BreathPhase);
        return Pack(birth, p, Mathf.Lerp(birth.BreathFloor, 1f, 0.5f + 0.5f * pulse), _driftSpeed);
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
