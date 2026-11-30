using Godot;
using System;
using System.Collections.Generic;

internal sealed class WindSeaHistory
{
    private const float PeakBuildSeconds = 5.0f;
    private const float PeakDecaySeconds = 19.0f;
    private const float HighWavenumberBuildSeconds = 3.0f;
    private const float HighWavenumberDecaySeconds = 7.0f;
    private const float HighWavenumberRatio = 2.5f;
    private const float SettledFraction = 0.00001f;
    private readonly FftSeaSpectrum.DirectionalWeights _direction;
    private readonly Mode[] _modes;
    private readonly WindResponse[] _responses;
    private readonly Vector4[] _targetSeeds;
    private readonly Vector4[] _currentSeeds;
    private readonly float _referencePower;
    private Vector2 _heading;
    private float _storm;
    private float? _windSpeed;
    private float _remaining;

    private readonly record struct WindResponse(float BuildSeconds, float DecaySeconds)
    {
        internal Vector2 WeightsAt(float seconds) =>
            new(1f - Mathf.Exp(-seconds / BuildSeconds), 1f - Mathf.Exp(-seconds / DecaySeconds));
    }

    private struct Mode(int responseIndex)
    {
        internal readonly int ResponseIndex = responseIndex;
        internal Vector2 Power;
        internal Vector2 TargetPower;
        internal Vector4 Phase;
    }

    internal WindSeaHistory(FftSeaSpectrum initial, Vector2 heading, float peakLengthM)
    {
        ArgumentNullException.ThrowIfNull(initial);
        if (!(float.IsFinite(peakLengthM) && peakLengthM > 0f))
            throw new ArgumentOutOfRangeException(nameof(peakLengthM));
        _direction = new(initial);
        (_modes, _responses) = CreateModes(initial, peakLengthM);
        _targetSeeds = new Vector4[_modes.Length];
        _currentSeeds = new Vector4[_modes.Length];
        Reset(heading, 0f);
        foreach (var mode in _modes) _referencePower += mode.Power.X + mode.Power.Y;
    }

    private static (Mode[], WindResponse[]) CreateModes(FftSeaSpectrum spectrum, float peakLengthM)
    {
        var modes = new Mode[spectrum.SeedsModes.Count];
        var responses = new List<WindResponse>();
        var indices = new Dictionary<WindResponse, int>();
        float peakFrequency = Mathf.Sqrt(FftSeaSpectrum.Gravity * Mathf.Tau / peakLengthM);
        for (int i = 0; i < modes.Length; i++)
        {
            float frequencyRatio = spectrum.PropagationModes[i].Z / peakFrequency;
            float highWavenumber = Mathf.Clamp((frequencyRatio * frequencyRatio - 1f) / (HighWavenumberRatio - 1f), 0f, 1f);
            var response = new WindResponse(Mathf.Lerp(PeakBuildSeconds, HighWavenumberBuildSeconds, highWavenumber),
                Mathf.Lerp(PeakDecaySeconds, HighWavenumberDecaySeconds, highWavenumber));
            if (!indices.TryGetValue(response, out int index))
            {
                index = responses.Count;
                indices.Add(response, index);
                responses.Add(response);
            }
            modes[i] = new Mode(index);
        }
        return (modes, responses.ToArray());
    }

    internal void Reset(Vector2 heading, float storm)
    {
        ValidateTarget(heading, storm);
        Retarget(heading, storm, null);
        SnapToTarget();
    }

    internal void Advance(Vector2 heading, float storm, float seconds, Span<Vector4> snapshot, float? windSpeedMps = null)
    {
        ValidateTarget(heading, storm);
        if (!(float.IsFinite(seconds) && seconds >= 0f)) throw new ArgumentOutOfRangeException(nameof(seconds));
        RequireSnapshotStorage(snapshot);
        if (windSpeedMps is float speed && !(float.IsFinite(speed) && speed > 0f)) throw new ArgumentOutOfRangeException(nameof(windSpeedMps));
        if (!heading.IsEqualApprox(_heading) || !Mathf.IsEqualApprox(storm, _storm) || windSpeedMps != _windSpeed)
            Retarget(heading, storm, windSpeedMps);
        if (seconds > 0 && _remaining > 0) BlendTowardTarget(seconds);
        _currentSeeds.AsSpan().CopyTo(snapshot);
    }

    internal void WriteResidual(Span<Vector4> snapshot)
    {
        RequireSnapshotStorage(snapshot);
        _currentSeeds.AsSpan().CopyTo(snapshot);
    }

    private void RequireSnapshotStorage(Span<Vector4> snapshot)
    {
        if (snapshot.Length != _modes.Length) throw new ArgumentException("Snapshot storage must cover the wind sea.", nameof(snapshot));
    }

    private void BlendTowardTarget(float seconds)
    {
        _remaining *= Mathf.Exp(-seconds / PeakDecaySeconds);
        if (_remaining < SettledFraction)
        {
            SnapToTarget();
            return;
        }
        Span<Vector2> weights = stackalloc Vector2[_responses.Length];
        for (int i = 0; i < weights.Length; i++) weights[i] = _responses[i].WeightsAt(seconds);
        float totalPower = 0f;
        for (int i = 0; i < _modes.Length; i++)
        {
            ref var mode = ref _modes[i];
            var response = weights[mode.ResponseIndex];
            mode.Power = new Vector2(AdvancePower(mode.Power.X, mode.TargetPower.X, response),
                AdvancePower(mode.Power.Y, mode.TargetPower.Y, response));
            float forward = Mathf.Sqrt(mode.Power.X);
            float reverse = Mathf.Sqrt(mode.Power.Y);
            _currentSeeds[i] = mode.Phase * new Vector4(forward, forward, reverse, reverse);
            totalPower += mode.Power.X + mode.Power.Y;
        }
        // Growth and decay overlap during a turn. The published shape keeps the variance set by the wind gain.
        float gain = Mathf.Sqrt(_referencePower / totalPower);
        for (int i = 0; i < _modes.Length; i++) _currentSeeds[i] *= gain;
    }

    private void Retarget(Vector2 heading, float storm, float? windSpeedMps)
    {
        if (!heading.IsEqualApprox(_heading) || windSpeedMps != _windSpeed)
        {
            _direction.Retarget(heading, windSpeedMps);
            _heading = heading;
            _windSpeed = windSpeedMps;
        }
        _storm = storm;
        _direction.WriteWindTarget(storm, _targetSeeds);
        for (int i = 0; i < _modes.Length; i++) ReadTarget(ref _modes[i], _targetSeeds[i]);
        _remaining = 1.0f;
    }

    private void SnapToTarget()
    {
        for (int i = 0; i < _modes.Length; i++) _modes[i].Power = _modes[i].TargetPower;
        _targetSeeds.AsSpan().CopyTo(_currentSeeds);
        _remaining = 0f;
    }

    private static void ReadTarget(ref Mode mode, Vector4 seed)
    {
        var forward = new Vector2(seed.X, seed.Y);
        var reverse = new Vector2(seed.Z, seed.W);
        mode.TargetPower = new Vector2(forward.LengthSquared(), reverse.LengthSquared());
        // A previously silent direction obtains its fixed quadrature from its first active target.
        if (mode.Phase.X == 0f && mode.Phase.Y == 0f && mode.TargetPower.X > 0f)
        {
            var phase = forward / Mathf.Sqrt(mode.TargetPower.X);
            mode.Phase.X = phase.X;
            mode.Phase.Y = phase.Y;
        }
        if (mode.Phase.Z == 0f && mode.Phase.W == 0f && mode.TargetPower.Y > 0f)
        {
            var phase = reverse / Mathf.Sqrt(mode.TargetPower.Y);
            mode.Phase.Z = phase.X;
            mode.Phase.W = phase.Y;
        }
    }

    private static float AdvancePower(float current, float target, Vector2 weight) =>
        Mathf.Lerp(current, target, target > current ? weight.X : weight.Y);

    private static void ValidateTarget(Vector2 heading, float storm)
    {
        if (!heading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(heading));
        if (!(storm >= 0f && storm <= 1f)) throw new ArgumentOutOfRangeException(nameof(storm));
    }
}
