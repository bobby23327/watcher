using Godot;
using System;

internal sealed class PlayerWadingRipples : IDisposable
{
    internal const float WidthMeters = 16f, CellMeters = WidthMeters / WadingRippleGpu.Resolution;
    private const double TickSeconds = 1.0 / 60, SleepSeconds = 4.5;
    private const int MaxSteps = 2;
    private const float MinimumWetDepth = 0.015f, FullContactDepth = 0.16f, MinimumSpeed = 0.05f;
    private static readonly StringName HeightParameter = "wading_height", WindowParameter = "wading_window";
    private readonly SurveyWalker _walker;
    private readonly Ocean _sea;
    private readonly ShaderMaterial _water;
    private readonly WadingRippleGpu _gpu;
    private Vector2I _lastOrigin, _olderOrigin;
    private int _historySteps;
    private double _remainder, _sinceMotion = SleepSeconds;
    internal int StepsPublished { get; private set; }
    internal bool MeasureDispatch { set => _gpu.MeasureDispatch = value; }

    internal PlayerWadingRipples(SurveyWalker walker, Ocean sea, ShaderMaterial water)
    {
        _walker = walker ?? throw new ArgumentNullException(nameof(walker));
        _sea = sea ?? throw new ArgumentNullException(nameof(sea));
        _water = water ?? throw new ArgumentNullException(nameof(water));
        _gpu = new WadingRippleGpu();
    }

    internal void Advance(double seconds, double environmentRate)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!double.IsFinite(environmentRate) || environmentRate < 0) throw new ArgumentOutOfRangeException(nameof(environmentRate));
        if (environmentRate == 0) return;
        Vector2 drive = ReadDrive();
        _sinceMotion = drive == Vector2.Zero ? _sinceMotion + seconds : 0;
        if (_sinceMotion >= SleepSeconds)
        {
            Sleep();
            return;
        }
        // Discard excess wall time during a stall rather than compete with the next physics frame.
        _remainder = Math.Min(_remainder + seconds, MaxSteps * TickSeconds);
        int count = (int)(_remainder / TickSeconds);
        if (count == 0) return;
        _remainder -= count * TickSeconds;
        var local = _sea.ToLocal(_walker.GlobalPosition);
        Publish(new(local.X, local.Z), drive, count);
    }

    private Vector2 ReadDrive()
    {
        float depth = _walker.WaterDepth;
        if (!float.IsFinite(depth)) throw new InvalidOperationException("Player water depth must be finite.");
        if (_walker.CurrentMedium != SurveyWalker.Medium.Land || depth <= MinimumWetDepth) return Vector2.Zero;
        var local = _sea.GlobalBasis.Inverse() * _walker.GetRealVelocity();
        var planar = new Vector2(local.X, local.Z);
        if (planar.LengthSquared() < MinimumSpeed * MinimumSpeed) return Vector2.Zero;
        return planar.LimitLength(_walker.FastWalkingSpeed) * Mathf.SmoothStep(MinimumWetDepth, FullContactDepth, depth);
    }

    private void Publish(Vector2 focus, Vector2 drive, int count)
    {
        var origin = (Vector2I)(focus / CellMeters).Floor() - Vector2I.One * (WadingRippleGpu.Resolution / 2);
        var first = NextStep(origin, focus, drive);
        var second = count == MaxSteps ? NextStep(origin, focus, drive) : default;
        _water.SetShaderParameter(HeightParameter, _gpu.Advance(first, second, count));
        _water.SetShaderParameter(WindowParameter, new Vector4(origin.X * CellMeters, origin.Y * CellMeters, WidthMeters, CellMeters));
        StepsPublished += count;
    }

    private WadingRippleGpu.Step NextStep(Vector2I origin, Vector2 focus, Vector2 drive)
    {
        var step = new WadingRippleGpu.Step(origin, _lastOrigin, _olderOrigin, _historySteps, CellMeters, focus, drive);
        _olderOrigin = _lastOrigin;
        _lastOrigin = origin;
        _historySteps = Math.Min(_historySteps + 1, 2);
        return step;
    }

    private void Sleep()
    {
        if (_historySteps > 0) _water.SetShaderParameter(WindowParameter, Vector4.Zero);
        _historySteps = 0;
        _remainder = 0;
    }

    public void Dispose()
    {
        Sleep();
        _water.SetShaderParameter(HeightParameter, default(Variant));
        _gpu.Dispose();
    }
}
