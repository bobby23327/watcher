using System;

namespace Watcher.Domain.Environment;

public enum GullActivity { Soaring, Entering, Landing, Settling, Perched, Turning, PushOff, Launching, Offshore }
public enum DepartureAction { Continue, FlyAround, Launch }

public static class GullFlightDecisions
{
    public static bool OnSupport(GullActivity activity) =>
        activity is GullActivity.Settling or GullActivity.Perched or GullActivity.Turning or GullActivity.PushOff;

    public static bool ShouldDepart(float departure, float pace) => departure > (pace - 5) * 0.16f + 0.10f;

    public static (GullActivity Next, DepartureAction Action) Evaluate(GullActivity current, bool departing, float restSeconds) =>
        (current, departing) switch {
            (GullActivity.Offshore, false) => (GullActivity.Soaring, DepartureAction.Continue),
            (GullActivity.Perched, _) when departing || restSeconds <= 0 => (GullActivity.Turning, DepartureAction.Continue),
            (GullActivity.Entering, true) => (current, DepartureAction.FlyAround),
            (GullActivity.Landing, true) => (current, DepartureAction.Launch),
            _ => (current, DepartureAction.Continue)
        };

    public static float ApproachCost(float distance, float opposingWind, float headingAlignment) =>
        distance + MathF.Max(0, opposingWind) * 0.75f + (1 - headingAlignment) * 2;
}
