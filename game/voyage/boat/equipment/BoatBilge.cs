using System;

internal sealed class BoatBilge
{
    internal const float CapacityLiters = 300f;
    internal const float PumpLitersPerSecond = 1f;
    private const double AutomaticStartLiters = 20d;
    private const double AutomaticStopLiters = 5d;
    private const double MaximumHeadMeters = 0.55d;
    private const double WeirLitersPerSecondPerMeterToThreeHalves = 400d;

    private double _liters;
    private bool _automatic;

    internal float Liters => (float)_liters;
    internal float FlowLitersPerSecond { get; private set; }
    internal bool PumpRunning => FlowLitersPerSecond > 0f;
    internal bool AutomaticPumpActive => _automatic;
    internal bool Manual { get; set; }

    internal bool Advance(float delta, ReadOnlySpan<float> rimHeads, bool powered)
    {
        if (!float.IsFinite(delta) || delta < 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        double inlet = InletRate(rimHeads);
        if (delta == 0f) return false;
        bool wasRunning = PumpRunning;
        double drained = powered && !Manual ? AdvanceAutomatic(delta, inlet) : AdvanceReservoir(delta, inlet, powered);
        FlowLitersPerSecond = (float)(drained / delta);
        return !wasRunning && PumpRunning;
    }

    internal void Restore(float liters, bool? automaticPumpActive = null)
    {
        if (!float.IsFinite(liters) || liters is < 0f or > CapacityLiters) throw new ArgumentOutOfRangeException(nameof(liters));
        _liters = liters;
        _automatic = _liters >= AutomaticStartLiters ||
            (_liters > AutomaticStopLiters && automaticPumpActive == true);
        FlowLitersPerSecond = 0f;
        Manual = false;
    }

    private static double InletRate(ReadOnlySpan<float> rimHeads)
    {
        if (rimHeads.IsEmpty) return 0d;
        double combinedHeads = 0d;
        foreach (float head in rimHeads)
        {
            if (!float.IsFinite(head)) throw new ArgumentOutOfRangeException(nameof(rimHeads), "Rim heads must be finite.");
            if (head <= BoatDeckFlood.EntryClearanceMeters) continue;
            double over = Math.Min((double)head - BoatDeckFlood.EntryClearanceMeters, MaximumHeadMeters);
            combinedHeads += over * Math.Sqrt(over);
        }
        // Each sample represents a share of the effective opening. Weir discharge scales with the head to the 3/2 power.
        return WeirLitersPerSecondPerMeterToThreeHalves * combinedHeads / rimHeads.Length;
    }

    private double AdvanceReservoir(double seconds, double inlet, bool manualPump)
    {
        double available = _liters + inlet * seconds;
        double drained = manualPump ? Math.Min(available, PumpLitersPerSecond * seconds) : 0d;
        _liters = Math.Min(CapacityLiters, available - drained);
        _automatic = _liters >= AutomaticStartLiters || (_automatic && _liters > AutomaticStopLiters);
        return drained;
    }

    private double AdvanceAutomatic(double seconds, double inlet)
    {
        if (!_automatic)
        {
            if (inlet == 0d) return 0d;
            double untilStart = (AutomaticStartLiters - _liters) / inlet;
            if (seconds < untilStart)
            {
                _liters += inlet * seconds;
                return 0d;
            }
            _liters = AutomaticStartLiters;
            _automatic = true;
            seconds -= untilStart;
        }
        double drawdown = PumpLitersPerSecond - inlet;
        double untilStop = drawdown > 0d ? (_liters - AutomaticStopLiters) / drawdown : double.PositiveInfinity;
        if (seconds < untilStop)
        {
            _liters = Math.Min(CapacityLiters, _liters - drawdown * seconds);
            return PumpLitersPerSecond * seconds;
        }
        _liters = AutomaticStopLiters;
        _automatic = false;
        return PumpLitersPerSecond * (untilStop + AutomaticCycleTime(seconds - untilStop, inlet, drawdown));
    }

    private double AutomaticCycleTime(double seconds, double inlet, double drawdown)
    {
        if (seconds == 0d || inlet == 0d) return 0d;
        double band = AutomaticStartLiters - AutomaticStopLiters;
        double refill = band / inlet;
        double pumping = band / drawdown;
        double period = refill + pumping;
        // A long step can traverse the same hysteresis band repeatedly under a constant head.
        double complete = Math.Floor(seconds / period) * pumping;
        double tail = seconds % period;
        if (tail < refill)
        {
            _liters += inlet * tail;
            return complete;
        }
        _automatic = true;
        _liters = AutomaticStartLiters - drawdown * (tail - refill);
        return complete + (tail - refill);
    }
}
