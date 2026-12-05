using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class VoyageRogueWaveDirector : IRogueWaveController
{
    private const int SpawnAttempts = 8;
    private const float AnomalyFadeThreshold = 0.10f;
    private const float EarlyDecayRate = 2.4f;

    private struct LiveWave
    {
        public ulong Id;
        public RogueWaveTier Tier;
        public Vector2 Center;
        public Vector2 Direction;
        public float HalfLength;
        public float HalfThickness;
        public float BaseHeight;
        public float TroughDepthRatio;
        public float SpeedMps;
        public float Steepness;
        public float SeedFraction;
        public float BaseFoam;
        public float BaseSpray;
        public float BaseChop;
        public float WaveBoost;
        public float HazardSeverity;
        public float AudioRangeMeters;
        public float Age;
        public float SpinUp;
        public float Travel;
        public float SpinDown;
        public float Phase;
        public float Strength;
        public bool Retiring;
    }

    private readonly Ocean _ocean;
    private readonly RogueWavePlacement _placement;
    private readonly Random _random;
    private readonly LiveWave[] _live = new LiveWave[RogueWaveSettings.HardSlotLimit];
    private readonly RogueWaveSlot[] _published = new RogueWaveSlot[RogueWaveSettings.HardSlotLimit];
    private RogueWaveConfig _config;
    private RogueWaveSettings _settings;
    private int _count;
    private ulong _nextId = 1;
    private double _spawnTimer;
    private Vector2 _origin;
    private float _lastStormWeight;

    internal VoyageRogueWaveDirector(Ocean ocean, RogueWavePlacement placement, ulong seed, RogueWaveConfig config = null)
    {
        _ocean = ocean ?? throw new ArgumentNullException(nameof(ocean));
        _placement = placement ?? throw new ArgumentNullException(nameof(placement));
        _random = new Random(HashSeed(seed));
        ApplyConfig(config ?? RogueWaveConfig.LoadDefault());
        _spawnTimer = _settings.SpawnIntervalSeconds.Min * 0.55f;
    }

    public RogueWaveConfig Config => _config;
    public bool AutoSpawnEnabled { get; set; } = true;
    public int ActiveCount => _count;
    internal ReadOnlySpan<RogueWaveSlot> Slots => _published.AsSpan(0, _count);
    internal Vector2 Origin => _origin;

    public void ApplyConfig(RogueWaveConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _settings = config.ToSettings();
        _config = config;
        _ocean.SetRogueWaveOpticalParameters(config.OpticalParameters());
        if (_count > 0) PublishCurrent();
    }

    internal void Step(float envDelta, Vector2 origin, Vector2 observerChart, Vector2 observerHeading,
        bool underway, float squallWeight, float windSpeedMps, float anomalyWeight)
    {
        _origin = origin;
        float windFactor = Mathf.Clamp((windSpeedMps - 7f) / 18f, 0f, 1f);
        _lastStormWeight = Mathf.Clamp(squallWeight * 0.70f + windFactor * 0.30f, 0f, 1f);

        bool deadCalm = anomalyWeight >= AnomalyFadeThreshold;
        AdvanceLive(envDelta, observerChart, deadCalm);

        if (_settings.Enabled && AutoSpawnEnabled && !deadCalm && underway && envDelta > 0f)
        {
            _spawnTimer -= envDelta * Mathf.Lerp(0.85f, 1.45f, _lastStormWeight);
            if (_spawnTimer <= 0d)
            {
                _spawnTimer = _settings.SpawnIntervalSeconds.Sample(_random.NextDouble());
                TryAutoSpawnCrossWave(observerChart, observerHeading, _lastStormWeight);
            }
        }
        PublishCurrent();
    }

    public bool TrySpawnAtWorld(RogueWaveTier tier, Vector2 worldXz, Vector2 travelDirection, bool ignoreClearance,
        out RogueWaveSlot spawned, out string reason)
    {
        spawned = default;
        if (_count >= RogueWaveSettings.HardSlotLimit)
        {
            reason = $"已达最大疯狗浪槽位上限（{RogueWaveSettings.HardSlotLimit}）";
            return false;
        }
        Vector2 dir = travelDirection.LengthSquared() > 1e-4f ? travelDirection.Normalized() : Vector2.Right;
        Vector2 chartCenter = worldXz + _origin;
        var spec = _settings.Tier(tier);
        float halfLen = spec.HalfLengthMeters.Sample(_random.NextDouble());
        if (!ignoreClearance && !_placement.IsClear(chartCenter, dir, halfLen, spec.MinimumChartDepthMeters, in _settings, out reason))
            return false;

        int index = AddLive(tier, chartCenter, dir, halfLen);
        PublishCurrent();
        spawned = _published[index];
        reason = "";
        return true;
    }

    public void ClearAll()
    {
        _count = 0;
        _ocean.ClearRogueWaves();
    }

    public void Reset(ulong? newSeed = null)
    {
        ClearAll();
        _spawnTimer = _settings.SpawnIntervalSeconds.Min * 0.6f;
        if (newSeed is ulong s) _nextId = Math.Max(_nextId, (s & 0xFFFF) + 1);
    }

    public string FormatStatus()
    {
        if (_count == 0)
            return _settings.Enabled && AutoSpawnEnabled ? "当前 0 道疯狗浪（自动巡航监测中）" : "当前 0 道疯狗浪（自动生成已停）";
        int c = 0, f = 0, m = 0;
        for (int i = 0; i < _count; i++)
        {
            switch (_live[i].Tier)
            {
                case RogueWaveTier.CrossSwell: c++; break;
                case RogueWaveTier.FreakWave: f++; break;
                case RogueWaveTier.MonsterWall: m++; break;
            }
        }
        return $"活动 {_count}/{_settings.MaxActiveSlots}（横涌 {c} · 疯狗浪 {f} · 巨浪墙 {m}）";
    }

    private void AdvanceLive(float delta, Vector2 observerChart, bool deadCalm)
    {
        if (delta <= 0f || _count == 0) return;
        float despawnSq = _settings.DespawnDistanceMeters * _settings.DespawnDistanceMeters;
        int write = 0;
        for (int i = 0; i < _count; i++)
        {
            var w = _live[i];
            if (deadCalm || w.Center.DistanceSquaredTo(observerChart) > despawnSq)
                RetireEarly(ref w);

            Vector2 nextCenter = w.Center + w.Direction * (w.SpeedMps * delta);
            var spec = _settings.Tier(w.Tier);
            if (!w.Retiring && !_placement.IsSafeTravelPosition(nextCenter, w.Direction, spec.MinimumChartDepthMeters, in _settings))
                RetireEarly(ref w);
            w.Center = nextCenter;

            float stepScale = w.Retiring && deadCalm ? EarlyDecayRate : 1f;
            w.Age += delta * stepScale;
            w.Strength = RogueWaveField.LifecycleEnvelope(w.Age, w.SpinUp, w.Travel, w.SpinDown);
            float totalLife = w.SpinUp + w.Travel + w.SpinDown;
            if (w.Age >= totalLife && w.Strength <= 0f) continue;

            w.Phase += delta * (1.25f + 0.08f * w.SpeedMps);
            if (w.Phase > Mathf.Tau * 64f) w.Phase -= Mathf.Tau * 64f;
            _live[write++] = w;
        }
        _count = write;
    }

    private static void RetireEarly(ref LiveWave w)
    {
        if (w.Retiring) return;
        w.Retiring = true;
        float decayStart = w.SpinUp + w.Travel;
        if (w.Age < decayStart) w.Age = MathF.Max(w.Age, decayStart);
    }

    private void TryAutoSpawnCrossWave(Vector2 observerChart, Vector2 observerHeading, float stormWeight)
    {
        if (_count >= _settings.MaxActiveSlots) return;
        float chance = Mathf.Lerp(_settings.BaseSpawnChance, _settings.StormSpawnChance, stormWeight);
        if (_random.NextDouble() > chance) return;

        Vector2 forward = observerHeading.LengthSquared() > 1e-4f ? observerHeading.Normalized() : Vector2.Up;
        var tier = _settings.ChooseTier(_random.NextDouble(), stormWeight);
        var spec = _settings.Tier(tier);
        float halfLen = spec.HalfLengthMeters.Sample(_random.NextDouble());

        for (int attempt = 0; attempt < SpawnAttempts; attempt++)
        {
            // Spawn diagonally off the port or starboard bow so the wave intercepts the boat's path laterally
            // with 6-10 seconds of clear visual and audio warning to turn into the crest!
            float sideSign = _random.Next(2) == 0 ? 1f : -1f;
            float crossAngleDeg = Range(_settings.CrossAngleMinDegrees, _settings.CrossAngleMaxDegrees);
            float bearingRad = sideSign * Mathf.DegToRad(crossAngleDeg);
            float spawnDist = Range(_settings.MinSpawnDistanceMeters, _settings.MaxSpawnDistanceMeters);

            // Lead the intercept point slightly ahead of the moving boat.
            Vector2 interceptPoint = observerChart + forward * Range(42f, 88f);
            Vector2 fromDir = forward.Rotated(bearingRad).Normalized();
            Vector2 spawnCenter = interceptPoint + fromDir * spawnDist;
            Vector2 travelDir = (interceptPoint - spawnCenter).Normalized();

            if (_placement.IsClear(spawnCenter, travelDir, halfLen, spec.MinimumChartDepthMeters, in _settings, out _))
            {
                AddLive(tier, spawnCenter, travelDir, halfLen);
                return;
            }
        }
    }

    private int AddLive(RogueWaveTier tier, Vector2 center, Vector2 direction, float halfLength)
    {
        var spec = _settings.Tier(tier);
        int idx = _count++;
        _live[idx] = new LiveWave
        {
            Id = _nextId++,
            Tier = tier,
            Center = center,
            Direction = direction.Normalized(),
            HalfLength = halfLength,
            HalfThickness = spec.HalfThicknessMeters.Sample(_random.NextDouble()),
            BaseHeight = spec.HeightMeters.Sample(_random.NextDouble()),
            TroughDepthRatio = spec.TroughDepthRatio,
            SpeedMps = spec.SpeedMetersPerSecond.Sample(_random.NextDouble()),
            Steepness = spec.Steepness.Sample(_random.NextDouble()),
            SeedFraction = (float)(_random.NextDouble() * 0.995d),
            BaseFoam = spec.FoamIntensity,
            BaseSpray = spec.SprayIntensity,
            BaseChop = spec.ChopIntensity,
            WaveBoost = spec.WaveBoost,
            HazardSeverity = spec.HazardSeverity,
            AudioRangeMeters = spec.AudioRangeMeters,
            Age = 0.05f,
            SpinUp = spec.SpinUpSeconds.Sample(_random.NextDouble()),
            Travel = spec.TravelSeconds.Sample(_random.NextDouble()),
            SpinDown = spec.SpinDownSeconds.Sample(_random.NextDouble()),
            Phase = Range(0f, Mathf.Tau),
            Strength = 0.02f,
            Retiring = false,
        };
        return idx;
    }

    private void PublishCurrent()
    {
        for (int i = 0; i < _count; i++) _published[i] = BuildSlot(in _live[i]);
        _ocean.PublishRogueWaves(_published.AsSpan(0, _count));
    }

    private RogueWaveSlot BuildSlot(in LiveWave w)
    {
        float height = w.BaseHeight * _settings.HeightMultiplier;
        return new RogueWaveSlot(
            w.Id,
            w.Tier,
            w.Center.X,
            w.Center.Y,
            w.Direction.X,
            w.Direction.Y,
            w.HalfLength,
            w.HalfThickness,
            height,
            height * w.TroughDepthRatio,
            w.Strength,
            w.Phase,
            w.SeedFraction,
            w.Steepness,
            w.SpeedMps,
            w.BaseFoam * _settings.FoamMultiplier,
            w.BaseSpray * _settings.SprayMultiplier,
            w.BaseChop * _settings.ChopMultiplier,
            w.WaveBoost,
            w.HazardSeverity,
            w.AudioRangeMeters);
    }

    private float Range(float min, float max) => min + (max - min) * (float)_random.NextDouble();

    private static int HashSeed(ulong value)
    {
        value = unchecked((value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94d049bb133111ebUL);
        return unchecked((int)(value ^ (value >> 31)));
    }
}
