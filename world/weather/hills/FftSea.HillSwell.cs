using System;

internal sealed partial class OffshoreSwellHistory
{
    // Only the hill field resumes this scalar history. The FFT retains its independently normalized directional seeds.
    private SwellLevel? _hillResume;

    internal readonly record struct SwellLevel(float StartRms, float TargetRms, double ElapsedSeconds)
    {
        internal bool Settled => ElapsedSeconds >= TransitionSeconds || StartRms == TargetRms;
        internal float RmsMeters
        {
            get
            {
                if (Settled) return TargetRms;
                double blend = BlendFraction(ElapsedSeconds);
                return (float)((1.0 - blend) * StartRms + blend * TargetRms);
            }
        }

        internal void Validate()
        {
            if (!float.IsFinite(StartRms) || StartRms < 0 || !float.IsFinite(TargetRms) || TargetRms < 0 ||
                !double.IsFinite(ElapsedSeconds) || ElapsedSeconds < 0 || ElapsedSeconds > TransitionSeconds)
                throw new ArgumentOutOfRangeException(nameof(SwellLevel));
        }
    }

    internal SwellLevel HillSwellLevel => _hillResume ?? (_hasTransition && _elapsed < TransitionSeconds
        ? new(_start.RmsMeters, _target.RmsMeters, _elapsed) : new(_target.RmsMeters, _target.RmsMeters, TransitionSeconds));

    internal void ResumeHillSwell(SwellLevel? level)
    {
        level?.Validate();
        _hillResume = level;
    }

    private void AdvanceHillResume(float elapsed)
    {
        if (_hillResume is not { } level) return;
        var next = level with { ElapsedSeconds = Math.Min(TransitionSeconds, level.ElapsedSeconds + elapsed) };
        bool nativeSettled = !_hasTransition || _elapsed >= TransitionSeconds || _start.RmsMeters == _target.RmsMeters;
        _hillResume = next.Settled && nativeSettled && next.TargetRms == _target.RmsMeters ? null : next;
    }
}

public partial class FftSea
{
    internal float EffectiveHillSwellRmsMeters => _swell.HillSwellLevel.RmsMeters;

    internal VoyageHillSwellState? CaptureVoyageHillSwell()
    {
        var level = _swell.HillSwellLevel;
        if (level.Settled && level.TargetRms == _initialSwell.RmsMeters) return null;
        return level.Settled ? new(level.TargetRms, level.TargetRms, 0) :
            new(level.StartRms, level.TargetRms, level.ElapsedSeconds);
    }

    internal void RestoreVoyageHillSwell(VoyageHillSwellState? saved) => _swell.ResumeHillSwell(saved?.ToLevel());
}
