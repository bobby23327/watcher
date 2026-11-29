using Godot;
using System;

internal enum WiperMode { Off, Auto, Low, High }

internal sealed class WindscreenWiper(WiperSector sector)
{
    internal const float SplashDelaySeconds = 0.30f;
    private const float StrongSplash = 0.42f;
    private const int FastSplashReturns = 2;
    private const float LowHalfCycle = 0.68f;
    private const float HighHalfCycle = 0.40f;
    private const float DryDrag = 0.17f;

    private enum Demand { Idle, Intermittent, Low, High }

    private bool _towardRight = true;
    private bool _countsAsFastReturn;
    private bool _splashWet;
    private float _phase;
    private float _halfCycle;
    private float _parkWait;
    private float _splashWait;
    private float _impactRate;
    private int _fastReturns;
    private Demand _rainDemand;

    internal WiperMode Mode { get; set; } = WiperMode.Auto;
    internal bool Moving { get; private set; }
    internal float Angle => Moving ? sector.SweepAngle(_phase, _towardRight) : sector.ParkAngle;
    internal float Direction => Moving ? (_towardRight ? -1f : 1f) : 0f;
    internal float Speed => Moving ? Mathf.Sin(Mathf.Pi * _phase) * HighHalfCycle / _halfCycle : 0f;
    internal float MotorLoad { get; private set; }

    internal void QueueSplash(float strength)
    {
        if (Mode == WiperMode.Auto && strength >= StrongSplash && _splashWait == 0f)
            _splashWait = SplashDelaySeconds;
    }

    internal void Advance(float seconds, WindscreenRain rain, WindscreenWater water, Action reversed)
    {
        _impactRate = rain.ImpactRate;
        _rainDemand = RainDemand(_impactRate, _rainDemand);
        if (Mode != WiperMode.Auto) CancelAutomaticBoost();
        while (seconds > 0f)
        {
            Demand demand = RequestedDrive(water);
            if (!Moving && CanStart(demand)) BeginLeg(true, demand, water);
            float step = Mathf.Min(seconds, Moving ? (1f - _phase) * _halfCycle : ParkSlice(demand));
            if (_splashWait > 0f) step = Mathf.Min(step, _splashWait);
            AdvanceStep(step, rain, water);
            seconds -= step;
            if (Moving && _phase == 1f) FinishLeg(water, reversed);
        }
        MotorLoad = Moving ? 1f - Mathf.SmoothStep(0f, 0.55f, water.WaterLoad) : 0f;
    }

    internal void Reset()
    {
        Moving = false;
        MotorLoad = 0f;
        _towardRight = true;
        _splashWet = false;
        _phase = _parkWait = 0f;
        _rainDemand = Demand.Idle;
        CancelAutomaticBoost();
    }

    private void AdvanceStep(float step, WindscreenRain rain, WindscreenWater water)
    {
        float from = _phase;
        if (Moving) _phase = step >= (1f - _phase) * _halfCycle ? 1f : _phase + step / _halfCycle;
        var sweep = Moving ? new WiperSweep(from, _phase, _towardRight) : default;
        water.Advance(rain, step, sweep);
        if (!Moving) _parkWait = Mathf.Max(0f, _parkWait - step);
        if (_splashWait <= 0f) return;
        _splashWait = Mathf.Max(0f, _splashWait - step);
        if (_splashWait > 0f) return;
        _fastReturns = FastSplashReturns;
        _countsAsFastReturn = false;
        if (Moving) _halfCycle = LegDuration(Demand.High, water);
    }

    private void FinishLeg(WindscreenWater water, Action reversed)
    {
        water.PileAtEnd(_towardRight);
        var demand = RequestedDrive(water);
        if (_towardRight)
        {
            BeginLeg(false, demand, water);
            reversed();
            return;
        }

        if (_countsAsFastReturn && _fastReturns > 0) _fastReturns--;
        _countsAsFastReturn = false;
        demand = RequestedDrive(water);
        if (demand >= Demand.Low)
        {
            BeginLeg(true, demand, water);
            reversed();
        }
        else
        {
            Moving = false;
            _parkWait = demand == Demand.Intermittent
                ? Mathf.Lerp(5f, 3f, Mathf.InverseLerp(1f, 10f, Mathf.Clamp(_impactRate, 1f, 10f))) : 0f;
        }
    }

    private void BeginLeg(bool towardRight, Demand demand, WindscreenWater water)
    {
        Moving = true;
        _towardRight = towardRight;
        _phase = _parkWait = 0f;
        if (towardRight) _countsAsFastReturn = Mode == WiperMode.Auto && _fastReturns > 0;
        _halfCycle = LegDuration(demand, water);
    }

    private static float LegDuration(Demand demand, WindscreenWater water) =>
        (demand == Demand.High ? HighHalfCycle : LowHalfCycle) * (1f + DryDrag * (1f - water.WaterLoad));

    private bool CanStart(Demand demand) => demand >= Demand.Low || demand == Demand.Intermittent && _parkWait <= 0f;
    private float ParkSlice(Demand demand) => demand == Demand.Intermittent ? _parkWait : float.PositiveInfinity;

    private Demand RequestedDrive(WindscreenWater water)
    {
        _splashWet = water.Residual > (_splashWet ? 0.13f : 0.33f);
        return Mode switch
        {
            WiperMode.Off => Demand.Idle,
            WiperMode.Auto when _fastReturns > 0 => Demand.High,
            WiperMode.Auto when _splashWet && _splashWait == 0f && _rainDemand < Demand.High => Demand.Low,
            WiperMode.Auto => _rainDemand,
            WiperMode.Low => Demand.Low,
            WiperMode.High => Demand.High,
            _ => throw new ArgumentOutOfRangeException(nameof(Mode))
        };
    }

    private static Demand RainDemand(float rate, Demand current)
    {
        if (rate >= (current == Demand.High ? 22f : 30f)) return Demand.High;
        if (rate >= (current >= Demand.Low ? 8f : 11f)) return Demand.Low;
        if (rate >= (current != Demand.Idle ? 0.65f : 1f)) return Demand.Intermittent;
        return Demand.Idle;
    }

    private void CancelAutomaticBoost()
    {
        _splashWait = 0f;
        _fastReturns = 0;
        _countsAsFastReturn = false;
    }
}
