using Godot;
using System;

internal sealed class BoatWake : IDisposable
{
    private const double TickSeconds = 1d / 30d;
    private const float TailLifetimeSeconds = 12f;
    private const float TailFadeStartSeconds = 9f;
    private const float MinimumShaftEnergy = 0.025f;
    private const float MaximumContinuousShaftTravel = 2.5f;
    private const float MinimumBowSpeed = 0.80f;
    private const float FullBowSpeed = 4.8f;
    private const float BowReach = 3.7f;
    private const float TransomReach = 3.45f;
    private const float WindDriftFraction = 0.018f;
    private const float MaximumWindDrift = 0.42f;

    private readonly Ocean _sea;
    private readonly BoatWakeGpu _gpu;
    private double _elapsed;
    private float _quietSeconds = TailLifetimeSeconds;
    private bool _continuingShaft;
    private Vector2 _previousShaft;
    private Vector2I _window;
    private Texture2D _field;
    private bool _disposed;

    internal BoatWake(Ocean sea)
    {
        _sea = sea ?? throw new ArgumentNullException(nameof(sea));
        if (DisplayServer.GetName() != "headless") _gpu = new BoatWakeGpu();
    }

    internal void Advance(float seconds, Transform3D renderedPose, Vector3 propellerPosition,
        Vector2 chartOrigin, Vector2 wind, float throttle, float propellerGrip, Vector2 waterRelativeVelocity, bool nearby)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Validate(seconds, renderedPose, propellerPosition, chartOrigin, wind, throttle, propellerGrip, waterRelativeVelocity);
        if (_gpu == null) return;
        if (!nearby)
        {
            Reset();
            return;
        }
        Vector2 ahead = Xz(-renderedPose.Basis.Z).Normalized();
        PublishBow(renderedPose.Origin, ahead, waterRelativeVelocity.Dot(ahead));
        float energy = ahead == Vector2.Zero ? 0f : Mathf.Sqrt(Mathf.Abs(throttle)) * propellerGrip;
        _quietSeconds = energy >= MinimumShaftEnergy ? 0f : _quietSeconds + seconds;
        if (_quietSeconds >= TailLifetimeSeconds) ClearField();
        else
        {
            AdvanceField(seconds, Xz(propellerPosition), chartOrigin, wind, ahead * -Mathf.Sign(throttle), energy);
            if (_field != null) PublishField(chartOrigin);
        }
    }

    private static void Validate(float seconds, Transform3D pose, Vector3 shaft, Vector2 origin,
        Vector2 wind, float throttle, float grip, Vector2 relative)
    {
        if (!float.IsFinite(seconds) || seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!pose.IsFinite() || !shaft.IsFinite() || !origin.IsFinite() || !wind.IsFinite() || !relative.IsFinite())
            throw new ArgumentException("The boat wake requires finite position and motion.");
        if (!float.IsFinite(throttle) || Mathf.Abs(throttle) > 1f) throw new ArgumentOutOfRangeException(nameof(throttle));
        if (!(grip >= 0f && grip <= 1f)) throw new ArgumentOutOfRangeException(nameof(grip));
    }

    private void AdvanceField(float seconds, Vector2 shaft, Vector2 chartOrigin, Vector2 wind, Vector2 jet, float energy)
    {
        _elapsed += seconds;
        if (_elapsed < TickSeconds) return;
        double remainder = _elapsed % TickSeconds;
        // The transport shader scales drift and decay by elapsed time in one dispatch.
        if (Step(shaft, chartOrigin, wind, jet, energy, (float)(_elapsed - remainder))) _elapsed = remainder;
    }

    private bool Step(Vector2 shaft, Vector2 chartOrigin, Vector2 wind, Vector2 jet, float energy, float seconds)
    {
        bool emitting = energy >= MinimumShaftEnergy;
        Vector2 chartShaft = chartOrigin + shaft;
        Vector2 previousShaft = StartOfShaftSweep(chartShaft);
        Vector2I window = WindowFor(chartShaft);
        Vector2 current = _sea.SampleVoyageWakeCurrent(shaft);
        Vector2 windage = (wind * WindDriftFraction).LimitLength(MaximumWindDrift);
        var input = new BoatWakeGpu.Input(window, chartShaft, previousShaft, jet, emitting ? energy : 0f,
            current + windage, current, seconds);
        if (!_gpu.TryAdvance(input, out var field)) return false;
        _window = window;
        _field = field;
        _previousShaft = chartShaft;
        _continuingShaft = emitting;
        return true;
    }

    private Vector2 StartOfShaftSweep(Vector2 shaft)
    {
        const float MaximumSweepSquared = MaximumContinuousShaftTravel * MaximumContinuousShaftTravel;
        return _continuingShaft && _previousShaft.DistanceSquaredTo(shaft) <= MaximumSweepSquared ? _previousShaft : shaft;
    }

    internal static Vector2I WindowFor(Vector2 chartPoint) =>
        (Vector2I)(chartPoint / BoatWakeGpu.CellMeters).Floor() - Vector2I.One * (BoatWakeGpu.Resolution / 2);

    private void PublishField(Vector2 chartOrigin)
    {
        Vector2 world = (Vector2)_window * BoatWakeGpu.CellMeters - chartOrigin;
        float visibility = 1f - Mathf.SmoothStep(TailFadeStartSeconds, TailLifetimeSeconds, _quietSeconds);
        var bounds = new Vector4(world.X, world.Y, 1f / BoatWakeGpu.WidthMeters, visibility);
        _sea.PresentVoyageWake(_field, bounds, TorusOffset(_window));
    }

    internal static Vector2 TorusOffset(Vector2I window)
    {
        const int AddressMask = BoatWakeGpu.Resolution - 1;
        return new Vector2(window.X & AddressMask, window.Y & AddressMask) / BoatWakeGpu.Resolution;
    }

    private void PublishBow(Vector3 position, Vector2 ahead, float speed)
    {
        float strength = Mathf.SmoothStep(MinimumBowSpeed, FullBowSpeed, Mathf.Abs(speed));
        if (strength <= 0f)
        {
            _sea.PresentVoyageBow(Vector4.Zero, Vector2.Zero);
            return;
        }
        Vector2 direction = speed >= 0f ? ahead : -ahead;
        Vector2 leading = Xz(position) + direction * (speed >= 0f ? BowReach : TransomReach);
        _sea.PresentVoyageBow(new(leading.X, leading.Y, Mathf.Abs(speed), strength), direction);
    }

    private void ClearField()
    {
        _elapsed = 0d;
        if (_field == null) return;
        _sea.PresentVoyageWake(null, Vector4.Zero, Vector2.Zero);
        _field = null;
        _gpu.ResetHistory();
        _continuingShaft = false;
    }

    internal void Reset()
    {
        if (_gpu == null || _disposed) return;
        _sea.PresentVoyageBow(Vector4.Zero, Vector2.Zero);
        ClearField();
        _quietSeconds = TailLifetimeSeconds;
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (GodotObject.IsInstanceValid(_sea)) Reset();
        _disposed = true;
        _gpu?.Dispose();
    }

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);
}
