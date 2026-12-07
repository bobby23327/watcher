using Godot;
using System;

internal readonly record struct LightningStrike(int Number, Vector3 Cloud, Vector3 End, bool ReachesSea,
    float Strength, float SecondStroke, float ThirdStroke, float CloudRadiusKm, float FourthStroke = float.PositiveInfinity)
{
    internal Vector3 SoundOrigin => ReachesSea ? End : Cloud;
}

internal readonly record struct LightningPulse(float Leader, float Core, float Branches, float Cloud, float CloudTravel = 0)
{
    internal LightningPulse Fade(float gain) => this with { Core = Core * gain, Branches = Branches * gain, Cloud = Cloud * gain };
}

// The storm clock schedules discharges. Each visible stroke gets several frames even when the island fast-forwards.
internal sealed class StormDischarges
{
    internal enum Readiness { Busy, Waiting, Ready, OpeningReady }
    private enum Phase { Quiet, Discharging, Clearing }
    internal const float InterStrikeCooldownSeconds = 2.5f;
    internal const float ShelfChargeThreshold = 0.45f;
    private const float CellChargeThreshold = 0.75f;
    internal const float StandardMinIntervalSeconds = 5f;
    internal const float StandardMaxIntervalSeconds = 12f;
    internal const float SupercellMinIntervalSeconds = 3.5f;
    internal const float SupercellMaxIntervalSeconds = 7.5f;
    internal const float ShelfMinIntervalSeconds = 6f;
    internal const float ShelfMaxIntervalSeconds = 13.5f;
    private readonly Func<Transform3D> _stationFrame;
    private readonly Func<Vector2, float> _meanDepth;
    private readonly Func<Vector2, float> _seaHeight;
    private OpeningStrike? _opening;
    private LightningStrike? _forecast;
    private float _warningSeconds;
    private const float LeaderSeconds = 0.13f;
    private const float ExtinctionSeconds = 1.16f;
    private const float ClearingSeconds = 0.36f;
    private const float MaxVisualStep = 1f / 30f;
    private Random _random = new(47149);
    private double _next;
    private double _cooldownWait;
    private double _selfCooldownRemaining;
    private double _displayWait = double.PositiveInfinity;
    private float _pendingAge;
    private float _age;
    private Phase _phase;
    private LightningPulse _releaseFrom;
    private int _serial;
    private readonly Func<int> _nextSequence;
    internal LightningStrike Strike { get; private set; }
    internal LightningPulse Pulse { get; private set; }
    internal double CooldownWait => _cooldownWait;
    internal float ReturnAge => _phase == Phase.Discharging ? _age - LeaderSeconds : -1;
    internal float Corona
    {
        get
        {
            if (_forecast is not { ReachesSea: true } strike ||
                strike.End.DistanceSquaredTo(_stationFrame().Origin) >= 300f * 300f) return 0;
            return 1f - Mathf.SmoothStep(0, _warningSeconds, (float)_displayWait);
        }
    }
    internal bool HasActiveStrike => _phase == Phase.Discharging;
    internal float ClearingGain => _phase == Phase.Clearing ? 1f - Mathf.SmoothStep(0f, ClearingSeconds, _age) : 0f;

    internal StormDischarges(Func<Transform3D> stationFrame, Func<Vector2, float> meanDepth, Func<Vector2, float> seaHeight, Func<int> nextSequence = null)
    {
        _nextSequence = nextSequence;
        _stationFrame = stationFrame ?? throw new ArgumentNullException(nameof(stationFrame));
        _meanDepth = meanDepth ?? throw new ArgumentNullException(nameof(meanDepth));
        _seaHeight = seaHeight ?? throw new ArgumentNullException(nameof(seaHeight));
        Reset();
    }

    internal void Reseed(int seed, OpeningStrike? opening = null)
    {
        _random = new Random(seed);
        Reset(opening);
    }

    internal void Rebase(Vector3 shift)
    {
        if (Strike.Number != 0) Strike = Translate(Strike, shift);
        if (_forecast is LightningStrike forecast) _forecast = Translate(forecast, shift);
    }

    private static LightningStrike Translate(LightningStrike strike, Vector3 shift) =>
        strike with { Cloud = strike.Cloud + shift, End = strike.End + shift };

    internal void Reset(OpeningStrike? opening = null)
    {
        _opening = opening;
        _forecast = null;
        _warningSeconds = Range(1f, 1.8f);
        _next = opening?.Delay ?? Range(StandardMinIntervalSeconds, StandardMaxIntervalSeconds);
        _cooldownWait = 0d;
        _selfCooldownRemaining = 0d;
        _pendingAge = 0f;
        _displayWait = double.PositiveInfinity;
        if (_phase != Phase.Discharging) return;
        _releaseFrom = Pulse;
        _age = 0;
        _phase = Phase.Clearing;
    }

    internal bool Advance(float delta, float frameSeconds, WeatherPreset preset, float charge, Vector2 cellKm,
        Vector2? shelfTravel = null, float frequencyScale = 1f)
    {
        var readiness = StepTimer(delta, frameSeconds, preset, charge, shelfTravel, frequencyScale);
        bool canFire = readiness == Readiness.OpeningReady
            || (readiness == Readiness.Ready && _selfCooldownRemaining <= 0d);
        if (canFire)
        {
            TriggerStrike(preset, charge, cellKm, shelfTravel);
            return true;
        }
        UpdateForecast(preset, charge, cellKm, shelfTravel, frequencyScale, _selfCooldownRemaining);
        return false;
    }

    internal Readiness StepTimer(float delta, float frameSeconds, WeatherPreset preset, float charge,
        Vector2? shelfTravel, float frequencyScale)
    {
        ValidateStep(delta, frameSeconds, charge, shelfTravel, frequencyScale);
        if (delta == 0f) return Readiness.Busy;
        _selfCooldownRemaining = Math.Max(0d, _selfCooldownRemaining - delta);
        float visualStep = Mathf.Min(delta, Mathf.Min(frameSeconds, MaxVisualStep));
        float rate = CountdownRate(preset, charge, shelfTravel.HasValue, frequencyScale);
        AdvanceCountdown(delta, visualStep, rate);
        if (_phase != Phase.Quiet)
        {
            AdvanceEnvelope(visualStep);
            return Readiness.Busy;
        }
        if (rate <= 0f)
        {
            _forecast = null;
            _cooldownWait = 0d;
            _pendingAge = 0f;
            return Readiness.Waiting;
        }
        if (_next > 0d) return Readiness.Waiting;
        return _opening.HasValue ? Readiness.OpeningReady : Readiness.Ready;
    }

    internal void TriggerStrike(WeatherPreset preset, float charge, Vector2 cellKm, Vector2? shelfTravel = null)
    {
        var strike = _forecast ?? (shelfTravel is Vector2 normal ? PlaceShelf(charge, cellKm, normal) : Place(preset, charge, cellKm));
        if (_forecast.HasValue && strike.ReachesSea)
            strike = strike with { End = strike.End with { Y = _seaHeight(new(strike.End.X, strike.End.Z)) } };
        Strike = strike with { Number = _nextSequence?.Invoke() ?? ++_serial };
        _forecast = null;
        _warningSeconds = Range(1f, 1.8f);
        _age = _pendingAge;
        _pendingAge = 0f;
        _cooldownWait = 0d;
        _next = SampleBaseInterval(preset, shelfTravel.HasValue);
        _selfCooldownRemaining = InterStrikeCooldownSeconds;
        _displayWait = double.PositiveInfinity;
        _opening = null;
        _phase = Phase.Discharging;
        Pulse = Sample(_age);
    }

    internal void UpdateForecast(WeatherPreset preset, float charge, Vector2 cellKm,
        Vector2? shelfTravel, float frequencyScale, double stationCooldownRemaining)
    {
        if (_phase != Phase.Quiet)
        {
            _displayWait = double.PositiveInfinity;
            return;
        }
        float rate = CountdownRate(preset, charge, shelfTravel.HasValue, frequencyScale);
        if (rate <= 0f)
        {
            _forecast = null;
            _displayWait = double.PositiveInfinity;
            return;
        }
        double timeToReady = _next > 0d ? _next / rate : 0d;
        double cooldown = _opening.HasValue ? 0d : Math.Max(_selfCooldownRemaining, stationCooldownRemaining);
        _displayWait = Math.Max(timeToReady, cooldown);
        if (_displayWait <= _warningSeconds)
            _forecast ??= shelfTravel is Vector2 normal ? PlaceShelf(charge, cellKm, normal) : Place(preset, charge, cellKm);
    }

    private static void ValidateStep(float delta, float frameSeconds, float charge, Vector2? shelfTravel, float frequencyScale)
    {
        if (delta < 0f || !float.IsFinite(delta) || frameSeconds < 0f || !float.IsFinite(frameSeconds))
            throw new ArgumentOutOfRangeException(nameof(delta));
        if (!float.IsFinite(charge) || charge < 0f)
            throw new ArgumentOutOfRangeException(nameof(charge));
        if (!float.IsFinite(frequencyScale) || frequencyScale <= 0f)
            throw new ArgumentOutOfRangeException(nameof(frequencyScale));
        if (shelfTravel.HasValue && !shelfTravel.Value.IsNormalized())
            throw new ArgumentException("Shelf travel must be a unit vector.", nameof(shelfTravel));
    }

    private float CountdownRate(WeatherPreset preset, float charge, bool isShelf, float frequencyScale)
    {
        if (charge <= 0f) return 0f;
        if (isShelf)
        {
            if (charge < ShelfChargeThreshold) return 0f;
            return _opening.HasValue ? 1f : Mathf.SmoothStep(ShelfChargeThreshold, 1f, charge) * frequencyScale;
        }
        if (preset is WeatherPreset.Thundershower or WeatherPreset.Supercell && charge < CellChargeThreshold)
            return 0f;
        return _opening.HasValue ? 1f : frequencyScale;
    }

    private void AdvanceCountdown(float delta, float visualStep, float rate)
    {
        if (rate <= 0f) return;
        if (_next > 0d)
        {
            _next -= delta * rate;
            if (_next > 0d) return;
            double overshoot = -_next / rate;
            _next = 0d;
            _cooldownWait = _phase == Phase.Quiet ? overshoot : 0d;
            _pendingAge = _phase == Phase.Quiet ? Mathf.Min((float)overshoot, visualStep) : 0f;
            return;
        }
        if (_phase == Phase.Quiet)
        {
            _cooldownWait += delta;
            _pendingAge = 0f;
        }
    }

    private float SampleBaseInterval(WeatherPreset preset, bool isShelf) =>
        isShelf ? Range(ShelfMinIntervalSeconds, ShelfMaxIntervalSeconds)
        : preset == WeatherPreset.Supercell ? Range(SupercellMinIntervalSeconds, SupercellMaxIntervalSeconds)
        : Range(StandardMinIntervalSeconds, StandardMaxIntervalSeconds);

    private void AdvanceEnvelope(float step)
    {
        _age += step;
        float duration = _phase == Phase.Clearing ? ClearingSeconds : ExtinctionSeconds;
        if (_age >= duration)
        {
            Pulse = default;
            _phase = Phase.Quiet;
            return;
        }
        Pulse = _phase == Phase.Clearing
            ? _releaseFrom.Fade(ClearingGain)
            : Sample(_age, step);
    }

    private LightningStrike PlaceShelf(float charge, Vector2 centerKm, Vector2 travel)
    {
        var normal = new Vector3(travel.X, 0f, travel.Y);
        var tangent = new Vector3(-travel.Y, 0f, travel.X) * (_random.Next(2) == 0 ? -1f : 1f);
        var center = new Vector3(centerKm.X * 1000f, _stationFrame().Origin.Y, centerKm.Y * 1000f);
        float lateral = Mathf.Lerp(180f, 3200f, Mathf.Pow(Range(0f, 1f), 1.45f));
        var cloud = center + tangent * lateral + normal * Range(-520f, 360f) + Vector3.Up * Range(540f, 2100f);
        var end = cloud + tangent.Rotated(Vector3.Up, Range(-0.40f, 0.40f)) * Range(600f, 1600f);
        float second = Range(0.18f, 0.33f);
        float third = _random.NextDouble() < 0.45f ? second + Range(0.14f, 0.27f) : float.PositiveInfinity;
        return new(0, cloud, end, false, Range(0.75f, 1.10f) * charge, second, third, Range(1.1f, 2.5f));
    }

    private LightningStrike Place(WeatherPreset preset, float charge, Vector2 cellKm)
    {
        bool cell = preset is WeatherPreset.Thundershower or WeatherPreset.Supercell;
        bool surface = _opening?.Terminal == LightningTerminal.Sea ||
            (_opening == null && _random.NextDouble() < (cell ? 0.42 : 0.76));
        var angles = _opening?.Bearings ?? new Vector2(-Mathf.Pi, Mathf.Pi);
        float angle = Range(angles.X, angles.Y);
        var bearing = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        var xz = StrikePosition(preset, cellKm, bearing, cell);
        bool ground = surface && _meanDepth(xz) > 0;
        float glowRadius = preset == WeatherPreset.Supercell ? 7f : cell ? 1.4f : 0.62f;
        float baseY = _stationFrame().Origin.Y + (cell ? CloudWind.ShowerBaseKm * 1000f : Range(670, 880));
        float cloudY = ground ? baseY : baseY + Range(380, preset == WeatherPreset.Supercell ? 3300 : 1400);
        var cloud = new Vector3(xz.X + Range(-100, 100), cloudY, xz.Y + Range(-100, 100));
        var end = ground ? new Vector3(xz.X, _seaHeight(xz), xz.Y)
            : cloud + new Vector3(bearing.X, 0.24f, bearing.Y) * (glowRadius * 900f);
        float second = ground ? Range(0.072f, 0.09f) : Range(0.19f, 0.29f);
        float third = _random.NextDouble() < 0.55 ? second + (ground ? Range(0.065f, 0.081f) : Range(0.16f, 0.24f)) : float.PositiveInfinity;
        float fourth = ground && float.IsFinite(third) && _random.NextDouble() < 0.35
            ? third + Range(0.055f, 0.065f) : float.PositiveInfinity;
        return new(0, cloud, end, ground, Range(0.84f, 1.14f) * charge, second, third, glowRadius, fourth);
    }

    private Vector2 StrikePosition(WeatherPreset preset, Vector2 cellKm, Vector2 bearing, bool cell)
    {
        var distances = _opening?.Distances ?? (preset == WeatherPreset.Supercell ? new Vector2(1100, 5400) :
            cell ? new Vector2(220, 1150) : new Vector2(170, 1450));
        var offset = bearing * Range(distances.X, distances.Y);
        if (cell) return cellKm * 1000 + offset;
        var world = _stationFrame() * new Vector3(offset.X, 0, offset.Y);
        return new Vector2(world.X, world.Z);
    }

    private LightningPulse Sample(float age, float interval = 0)
    {
        float t = age - LeaderSeconds;
        float attack = Strike.ReachesSea ? 0.018f : 0.14f;
        float decay = Strike.ReachesSea ? 0.014f : 0.045f;
        float first = Stroke(t, attack, decay, interval);
        float later = 0.85f * Stroke(t - Strike.SecondStroke, attack, decay, interval)
            + 0.65f * Stroke(t - Strike.ThirdStroke, attack, decay, interval)
            + 0.53f * Stroke(t - Strike.FourthStroke, attack, decay, interval);
        float leader = Mathf.SmoothStep(0f, LeaderSeconds, age);
        float pilot = 0.045f * leader * (1f - Mathf.SmoothStep(0f, 0.14f, t));
        float afterglow = Stroke(t, 0.15f, 0.14f);
        float strength = Strike.Strength * (1f - Mathf.SmoothStep(0.82f, ExtinctionSeconds, age));
        float travel = Strike.ReachesSea ? 0f : Mathf.SmoothStep(0, Strike.SecondStroke + 0.06f, t);
        return new(leader, strength * (first + later + pilot + 0.025f * afterglow),
            strength * (first + 0.16f * later + pilot), strength * (0.72f * (first + later) + 0.26f * afterglow + pilot), travel);
    }

    private static float Stroke(float age, float attack, float decay, float interval = 0)
    {
        if (age <= 0) return 0;
        if (age < attack) return Mathf.SmoothStep(0, attack, age);
        // Preserve a brief peak that falls between two rendered frames.
        if (age - interval < attack) return 1;
        float elapsed = (age - attack) / decay;
        return (1f + elapsed) * Mathf.Exp(-elapsed);
    }

    private float Range(float min, float max) => Mathf.Lerp(min, max, _random.NextSingle());
}
