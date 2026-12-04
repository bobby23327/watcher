using Godot;
using System;

internal readonly record struct FlotsamDriftSource(Vector2 ChartXZ, Vector2 Wind, double TideHour);
internal enum FlotsamDriftState { Afloat, Stranded, LeftChart, Sunk }
internal readonly record struct FlotsamDriftPoint(Vector2 ChartXZ, FlotsamDriftState State, int Coast = -1);

internal sealed class FlotsamDrift
{
    internal const int StepSeconds = 8;
    private const int SimulatedDays = 3;
    internal const int StepCount = SimulatedDays * (int)IslandClock.DaySeconds / StepSeconds;
    private const float Windage = 0.025f;
    private const float WindDecaySeconds = 320f;
    private const float RefloatingWaterFraction = 0.35f;
    private const float ShoreExitMeters = 0.75f;
    private const int ShoreHoldSteps = (int)IslandClock.DaySeconds / (int)Ocean.SemidiurnalCyclesPerDay / StepSeconds;

    private readonly FlotsamCoastalContact _shore;
    private readonly Rect2 _bounds;
    internal VoyageSurfaceCurrentMap Currents { get; }

    internal FlotsamDrift(VoyageChart chart)
    {
        _bounds = chart.Bounds;
        _shore = new(chart);
        Currents = new(chart);
    }

    internal sealed class Track
    {
        private readonly FlotsamDriftPoint[] _points = new FlotsamDriftPoint[StepCount + 1];
        private Vector2 _offshore;
        private int _strandedAt;
        internal FlotsamDriftSource Source { get; }
        internal int LastStep { get; private set; }
        internal ReadOnlySpan<FlotsamDriftPoint> Points => _points.AsSpan(0, LastStep + 1);
        internal bool Complete => LastStep == StepCount || _points[LastStep].State == FlotsamDriftState.LeftChart;

        internal Track(FlotsamDriftSource source)
        {
            Source = source;
            _points[0] = new(source.ChartXZ, FlotsamDriftState.Afloat);
        }

        internal void Advance(FlotsamDrift drift)
        {
            if (Complete) throw new InvalidOperationException("A completed flotsam track cannot advance.");
            FlotsamDriftPoint current = _points[LastStep];
            _points[LastStep + 1] = current.State == FlotsamDriftState.Stranded
                ? Refloating(drift, current) : Advect(drift, current);
            LastStep++;
        }

        private FlotsamDriftPoint Advect(FlotsamDrift drift, FlotsamDriftPoint from)
        {
            float age = LastStep * StepSeconds;
            Vector2 middle = from.ChartXZ + drift.Velocity(Source, from.ChartXZ, age) * (StepSeconds / 2f);
            Vector2 to = from.ChartXZ + drift.Velocity(Source, middle, age + StepSeconds / 2f) * StepSeconds;
            if (!drift._bounds.HasPoint(to)) return new(to, FlotsamDriftState.LeftChart);
            if (!drift._shore.TryContact(from.ChartXZ, to, out Vector2 contact, out int coast))
                return new(to, FlotsamDriftState.Afloat);
            _offshore = (from.ChartXZ - to).Normalized();
            _strandedAt = LastStep + 1;
            return new(contact, FlotsamDriftState.Stranded, coast);
        }

        private FlotsamDriftPoint Refloating(FlotsamDrift drift, FlotsamDriftPoint from)
        {
            if (LastStep - _strandedAt < ShoreHoldSteps) return from;
            float age = (LastStep + 1) * StepSeconds;
            double phase = Phase(Source, age);
            if (Math.Sin(phase) < RefloatingWaterFraction) return from;
            if (drift.Velocity(Source, from.ChartXZ, age).Dot(_offshore) <= 0f) return from;
            return new(from.ChartXZ + _offshore * ShoreExitMeters, FlotsamDriftState.Afloat);
        }

        internal FlotsamDriftPoint At(double age)
        {
            double step = Math.Max(0d, age) / StepSeconds;
            int index = (int)Math.Min(step, LastStep);
            var point = _points[index];
            if (index < LastStep)
                return point with { ChartXZ = point.ChartXZ.Lerp(_points[index + 1].ChartXZ, (float)(step - index)) };
            return Complete && point.State == FlotsamDriftState.Afloat && step >= StepCount
                ? point with { State = FlotsamDriftState.Sunk } : point;
        }
    }

    private Vector2 Velocity(FlotsamDriftSource source, Vector2 at, float age) =>
        Currents.Sample(at, Phase(source, age)) + source.Wind * (Windage * MathF.Exp(-age / WindDecaySeconds));

    private static double Phase(FlotsamDriftSource source, float age) =>
        Ocean.SemidiurnalTidePhase(source.TideHour + age * IslandClock.HoursPerDay / IslandClock.DaySeconds);
}
