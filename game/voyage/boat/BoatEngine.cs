using Godot;

internal enum BoatEngineMode { Off, Starting, Running }

internal sealed class BoatEngine
{
    internal const float TankLiters = 120f;
    internal const float AmbientOilTemperatureC = 20f;
    internal const float IdleRpm = 800f;
    internal const float RatedRpm = 5_500f;
    private const float StartingRpm = 420f;
    private const float StarterSeconds = 0.45f;
    private const float UnloadedRpmRise = 650f;
    private const float ReentryRpmDrop = 420f;
    private const float ImpactDecay = 6f;
    private const float MinimumHeatupSeconds = 32f;
    private const float CooldownSeconds = 95f;
    private const float IdleConsumptionLitersPerHour = 2f;
    private const float FullConsumptionLitersPerHour = 30f;
    private const float SecondsPerHour = 3_600f;

    private float _startTimer;
    private float _impactLoad;
    private float _phase;

    internal BoatEngineMode Mode { get; private set; } = BoatEngineMode.Running;
    internal float Rpm { get; private set; } = IdleRpm;
    internal float FuelLiters { get; private set; } = TankLiters;
    internal float OilTemperatureC { get; private set; } = AmbientOilTemperatureC;
    internal float LeverTremorDegrees { get; private set; }

    internal bool Toggle()
    {
        if (Mode != BoatEngineMode.Off)
        {
            Mode = BoatEngineMode.Off;
            _startTimer = 0f;
            return false;
        }
        Mode = BoatEngineMode.Starting;
        _startTimer = StarterSeconds;
        return true;
    }

    internal void Step(float throttle, float grip, float load, float delta, float authority = 1f)
    {
        if (Mode == BoatEngineMode.Starting)
        {
            _startTimer -= delta;
            if (_startTimer <= 0f) Mode = BoatEngineMode.Running;
        }
        float power = Mathf.Abs(throttle);
        float targetRpm = Mode switch
        {
            BoatEngineMode.Running => RunningRpm(power, grip, load),
            BoatEngineMode.Starting => StartingRpm,
            _ => 0f,
        };
        targetRpm *= authority;
        Rpm = Mathf.Lerp(Rpm, targetRpm, 1f - Mathf.Exp(-8f * delta));
        if (targetRpm == 0f && Rpm < 8f) Rpm = 0f;
        _impactLoad *= Mathf.Exp(-ImpactDecay * delta);
        UpdateReadings(power, load, delta, authority > 0f);
    }

    private float RunningRpm(float power, float grip, float load)
    {
        float demand = Mathf.Lerp(IdleRpm, RatedRpm, power);
        float vent = UnloadedRpmRise * power * (1f - grip);
        float impact = ReentryRpmDrop * _impactLoad * power * Mathf.Max(load, grip);
        return Mathf.Max(IdleRpm, demand + vent - impact);
    }

    private void UpdateReadings(float power, float load, float delta, bool powered)
    {
        bool running = powered && Mode == BoatEngineMode.Running;
        if (running)
        {
            float consumption = Mathf.Lerp(IdleConsumptionLitersPerHour, FullConsumptionLitersPerHour, power);
            FuelLiters = Mathf.Max(0f, FuelLiters - consumption * delta / SecondsPerHour);
        }
        float target = running ? Mathf.Lerp(65f, 98f, load) : AmbientOilTemperatureC;
        float interval = running ? MinimumHeatupSeconds : CooldownSeconds;
        OilTemperatureC = Mathf.Lerp(OilTemperatureC, target, 1f - Mathf.Exp(-delta / interval));
        // A subharmonic keeps the lever vibration readable at a 60 Hz physics rate.
        _phase = Mathf.PosMod(_phase + Mathf.Tau * Rpm * delta / (60f * 6f), Mathf.Tau);
        LeverTremorDegrees = Mathf.Sin(_phase) * Mathf.Clamp(Rpm / RatedRpm, 0f, 1f) * 0.18f;
    }

    internal void ApplyBowLoad(float strength) => _impactLoad = Mathf.Max(_impactLoad, strength);

    internal void Restore(bool running, float fuelLiters, float oilTemperatureC)
    {
        Mode = running ? BoatEngineMode.Running : BoatEngineMode.Off;
        Rpm = running ? IdleRpm : 0f;
        FuelLiters = fuelLiters;
        OilTemperatureC = oilTemperatureC;
        _startTimer = _impactLoad = _phase = LeverTremorDegrees = 0f;
    }
}
