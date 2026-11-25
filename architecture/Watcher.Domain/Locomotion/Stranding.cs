using System;

namespace Watcher.Domain.Locomotion;

public readonly record struct SupportMotion(float Lift, float SpeedSquared, float SpinSquared);

public sealed class Stranding
{
    private const float SettleSeconds = 1.25f, RefloatSeconds = 0.45f;
    private const float SupportLift = 0.85f, SettledSpeedSquared = 0.12f, SettledSpinSquared = 0.25f;
    public bool Stranded { get; private set; }
    private float _elapsed;

    public bool Advance(float seconds, SupportMotion motion, Func<bool> hasSupport)
    {
        ArgumentNullException.ThrowIfNull(hasSupport);
        if (!float.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!float.IsFinite(motion.Lift) || !float.IsFinite(motion.SpeedSquared)
            || !float.IsFinite(motion.SpinSquared) || motion.SpeedSquared < 0 || motion.SpinSquared < 0)
            throw new ArgumentOutOfRangeException(nameof(motion));
        bool transition = Stranded ? motion.Lift > SupportLift && !hasSupport()
            : motion.Lift < SupportLift && motion.SpeedSquared < SettledSpeedSquared
                && motion.SpinSquared < SettledSpinSquared && hasSupport();
        _elapsed = transition ? _elapsed + seconds : 0;
        if (_elapsed < (Stranded ? RefloatSeconds : SettleSeconds)) return false;
        Stranded = !Stranded;
        _elapsed = 0;
        return true;
    }
}
