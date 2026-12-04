using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class VoyageWhirlpoolDirector : IWhirlpoolController
{
    private const int RandomSiteAttempts = 12;
    private const int DebugSearchRings = 5;
    private const int DebugSearchDirections = 12;
    private const float ForwardHalfFanRadians = 75f * Mathf.Pi / 180f;
    private const float AnomalyFadeThreshold = 0.10f;
    private const float EarlyDecayRate = 2.6f;

    private struct LiveWhirlpool
    {
        public ulong Id;
        public WhirlpoolTier Tier;
        public Vector2 Center;
        public Vector2 DriftVelocity;
        public float OuterRadius;
        public float CoreRatio;
        public float BaseDepth;
        public float BaseRimHeight;
        public float BaseSwirlSpeed;
        public float BaseRadialSpeed;
        public float SpinSign;
        public float EllipseCos;
        public float EllipseSin;
        public float InvAspect;
        public int ArmCount;
        public float SeedFraction;
        public float BaseFoamIntensity;
        public float WaveDamping;
        public float BaseMistIntensity;
        public int DebrisCount;
        public float AudioRangeMeters;
        public float HazardSeverity;
        public float Age;
        public float SpinUp;
        public float Sustain;
        public float SpinDown;
        public float Phase;
        public float Strength;
        public bool Retiring;
    }

    private readonly Ocean _ocean;
    private readonly WhirlpoolPlacement _placement;
    private readonly Random _random;
    private readonly LiveWhirlpool[] _live = new LiveWhirlpool[WhirlpoolSettings.HardSlotLimit];
    private readonly WhirlpoolSlot[] _published = new WhirlpoolSlot[WhirlpoolSettings.HardSlotLimit];
    private WhirlpoolConfig _config;
    private WhirlpoolSettings _settings;
    private int _count;
    private ulong _nextId = 1;
    private double _spawnTimer;
    private Vector2 _origin;
    private Vector2 _lastPlayerChart;
    private Vector2 _lastBoatChart;
    private Vector2 _lastCurrentHeading = Vector2.Right;
    private float _lastStormWeight;

    internal VoyageWhirlpoolDirector(Ocean ocean, WhirlpoolPlacement placement, ulong seed, WhirlpoolConfig config = null)
    {
        _ocean = ocean ?? throw new ArgumentNullException(nameof(ocean));
        _placement = placement ?? throw new ArgumentNullException(nameof(placement));
        _random = new Random(HashSeed(seed));
        ApplyConfig(config ?? WhirlpoolConfig.LoadDefault());
        _spawnTimer = _settings.SpawnCheckIntervalSeconds * 0.45f;
    }

    public WhirlpoolConfig Config => _config;
    public bool AutoSpawnEnabled { get; set; } = true;
    public bool DebugRingsVisible { get; set; }
    public int ActiveCount => _count;
    public int ActiveMajorCount => CountMajor();
    internal ReadOnlySpan<WhirlpoolSlot> Slots => _published.AsSpan(0, _count);
    internal Vector2 Origin => _origin;

    public void ApplyConfig(WhirlpoolConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _settings = config.ToSettings();
        _config = config;
        _ocean.SetWhirlpoolOpticalParameters(config.OpticalParameters());
        if (_count > 0) PublishCurrent();
    }

    internal void Step(float environmentDelta, Vector2 origin, Vector2 observerChart, Vector2 observerHeading,
        bool underway, Vector2 playerChart, Vector2 boatChart, float squallWeight, float windSpeedMps,
        float anomalyWeight, Vector2 surfaceCurrent)
    {
        _origin = origin;
        _lastPlayerChart = playerChart;
        _lastBoatChart = boatChart;
        if (surfaceCurrent.LengthSquared() > 1e-4f) _lastCurrentHeading = surfaceCurrent.Normalized();
        float windFactor = Mathf.Clamp((windSpeedMps - 8f) / 20f, 0f, 1f);
        float currentBoost = Mathf.Clamp((surfaceCurrent.Length() - 0.35f) * 0.35f, 0f, 0.25f);
        _lastStormWeight = Mathf.Clamp(squallWeight * 0.72f + windFactor * 0.28f + currentBoost, 0f, 1f);

        bool deadCalm = anomalyWeight >= AnomalyFadeThreshold;
        AdvanceLive(environmentDelta, observerChart, deadCalm);

        if (_settings.Enabled && AutoSpawnEnabled && !deadCalm && environmentDelta > 0f)
        {
            _spawnTimer -= environmentDelta;
            if (_spawnTimer <= 0d)
            {
                _spawnTimer = _settings.SpawnCheckIntervalSeconds;
                TryAutoSpawn(observerChart, observerHeading, underway, _lastStormWeight);
            }
        }
        PublishCurrent();
    }

    public bool TrySpawnAtWorld(WhirlpoolTier tier, Vector2 worldXz, bool ignoreStandoff, out WhirlpoolSlot spawned, out string reason)
    {
        spawned = default;
        if (_count >= WhirlpoolSettings.HardSlotLimit)
        {
            reason = $"已达最大并发槽位上限（{WhirlpoolSettings.HardSlotLimit}）";
            return false;
        }
        Vector2 targetChart = worldXz + _origin;
        var spec = _settings.Tier(tier);
        float radius = spec.DiameterMeters.Sample(_random.NextDouble()) * 0.5f;
        if (!TryResolveDebugSite(targetChart, radius, spec.MinimumChartDepthMeters, ignoreStandoff, out Vector2 resolved, out reason))
            return false;

        int index = AddLive(tier, resolved, radius, _lastCurrentHeading);
        PublishCurrent();
        spawned = _published[index];
        return true;
    }

    public bool TrySpawnClusterAtWorld(Vector2 worldXz, bool ignoreStandoff, out int spawnedCount, out string reason)
    {
        spawnedCount = 0;
        int available = WhirlpoolSettings.HardSlotLimit - _count;
        if (available < 3)
        {
            reason = "可用槽位不足 3 个，请先清除部分漩涡";
            return false;
        }
        Vector2 anchorChart = worldXz + _origin;
        bool motherStyle = _random.NextDouble() < 0.55d;
        spawnedCount = SpawnClusterNear(anchorChart, _lastCurrentHeading, _lastStormWeight, !ignoreStandoff, motherStyle, maxNew: Math.Min(available, 5));
        if (spawnedCount == 0)
        {
            reason = "目标附近深水开阔水域不足，请瞄准更宽阔外海";
            return false;
        }
        PublishCurrent();
        reason = "";
        return true;
    }

    public void ClearAll()
    {
        _count = 0;
        _ocean.ClearWhirlpools();
    }

    public void Reset(ulong? newSeed = null)
    {
        ClearAll();
        _spawnTimer = _settings.SpawnCheckIntervalSeconds * 0.5f;
        if (newSeed is ulong s) _nextId = Math.Max(_nextId, (s & 0xFFFF) + 1);
    }

    public string FormatStatus()
    {
        if (_count == 0) return _settings.Enabled && AutoSpawnEnabled ? "当前 0 个活动漩涡（自动生成中）" : "当前 0 个活动漩涡（自动生成已停）";
        int s = 0, m = 0, l = 0, xl = 0;
        for (int i = 0; i < _count; i++)
        {
            switch (_live[i].Tier)
            {
                case WhirlpoolTier.Small: s++; break;
                case WhirlpoolTier.Medium: m++; break;
                case WhirlpoolTier.Large: l++; break;
                case WhirlpoolTier.ExtraLarge: xl++; break;
            }
        }
        return $"活动 {_count}/{_settings.MaxActiveSlots}（小 {s} · 中 {m} · 大 {l} · 超大 {xl}）";
    }

    internal int DebrisCountForSlot(int index) => (uint)index < (uint)_count ? _live[index].DebrisCount : 0;

    private void AdvanceLive(float delta, Vector2 observerChart, bool deadCalm)
    {
        if (delta <= 0f || _count == 0) return;
        float despawnSq = _settings.DespawnDistanceMeters * _settings.DespawnDistanceMeters;
        int write = 0;
        for (int i = 0; i < _count; i++)
        {
            var wp = _live[i];
            if (deadCalm || wp.Center.DistanceSquaredTo(observerChart) > despawnSq)
                RetireEarly(ref wp);

            if (!wp.Retiring)
            {
                Vector2 nextPos = wp.Center + wp.DriftVelocity * delta;
                var spec = _settings.Tier(wp.Tier);
                if (_placement.IsSafeDriftPosition(nextPos, wp.OuterRadius, spec.MinimumChartDepthMeters, in _settings))
                    wp.Center = nextPos;
                else
                    RetireEarly(ref wp);
            }

            float stepScale = wp.Retiring && deadCalm ? EarlyDecayRate : 1f;
            wp.Age += delta * stepScale;
            wp.Strength = WhirlpoolField.LifecycleEnvelope(wp.Age, wp.SpinUp, wp.Sustain, wp.SpinDown);
            float totalLife = wp.SpinUp + wp.Sustain + wp.SpinDown;
            if (wp.Age >= totalLife && wp.Strength <= 0f) continue;

            var slotPreview = BuildSlot(in wp);
            wp.Phase += WhirlpoolField.AngularSpeedRadPerSecond(in slotPreview) * delta * (0.45f + 0.55f * wp.Strength);
            if (wp.Phase > Mathf.Tau * 64f) wp.Phase -= Mathf.Tau * 64f;
            _live[write++] = wp;
        }
        _count = write;
    }

    private static void RetireEarly(ref LiveWhirlpool wp)
    {
        if (wp.Retiring) return;
        wp.Retiring = true;
        float decayStart = wp.SpinUp + wp.Sustain;
        if (wp.Age < decayStart) wp.Age = MathF.Max(wp.Age, decayStart);
    }

    private void TryAutoSpawn(Vector2 observerChart, Vector2 observerHeading, bool underway, float stormWeight)
    {
        if (_count >= _settings.MaxActiveSlots) return;
        float chance = Mathf.Lerp(_settings.BaseSpawnChance, _settings.StormSpawnChance, stormWeight);
        if (_random.NextDouble() > chance) return;

        int room = _settings.MaxActiveSlots - _count;
        if (room >= 3 && _random.NextDouble() < _settings.ClusterChance)
        {
            Vector2 heading = underway && observerHeading.LengthSquared() > 0.01f ? observerHeading.Normalized() : _lastCurrentHeading;
            float angle = underway ? Range(-ForwardHalfFanRadians, ForwardHalfFanRadians) : Range(-Mathf.Pi, Mathf.Pi);
            float distance = Range(_settings.MinSpawnDistanceMeters, _settings.MaxSpawnDistanceMeters);
            Vector2 anchor = observerChart + heading.Rotated(angle) * distance;
            bool motherStyle = _random.NextDouble() < 0.55d;
            if (SpawnClusterNear(anchor, _lastCurrentHeading, stormWeight, checkStandoff: true, motherStyle, Math.Min(room, 5)) > 0)
                return;
        }

        bool allowMajor = CountMajor() < _settings.MaxMajorActive;
        var tier = _settings.ChooseTier(_random.NextDouble(), stormWeight, allowMajor);
        var spec = _settings.Tier(tier);
        float radius = spec.DiameterMeters.Sample(_random.NextDouble()) * 0.5f;
        if (TryFindRandomSite(observerChart, observerHeading, underway, radius, spec.MinimumChartDepthMeters, out Vector2 site))
            AddLive(tier, site, radius, _lastCurrentHeading);
    }

    private bool TryFindRandomSite(Vector2 observerChart, Vector2 heading, bool underway, float radius, float minDepth, out Vector2 site)
    {
        Vector2 forward = heading.LengthSquared() > 0.01f ? heading.Normalized() : Vector2.Right;
        float minDist = Mathf.Max(_settings.MinSpawnDistanceMeters, radius + _settings.PlayerStandoffMeters + 20f);
        float maxDist = Mathf.Max(minDist + 80f, _settings.MaxSpawnDistanceMeters);

        for (int attempt = 0; attempt < RandomSiteAttempts; attempt++)
        {
            bool useFan = underway && attempt < RandomSiteAttempts - 4;
            float angle = useFan ? Range(-ForwardHalfFanRadians, ForwardHalfFanRadians) : Range(-Mathf.Pi, Mathf.Pi);
            float dist = Range(minDist, maxDist);
            Vector2 candidate = observerChart + forward.Rotated(angle) * dist;
            if (_placement.IsClear(candidate, radius, minDepth, in _settings, _published.AsSpan(0, _count),
                _lastPlayerChart, _lastBoatChart, checkStandoff: true, out _))
            {
                site = candidate;
                return true;
            }
        }
        site = default;
        return false;
    }

    private bool TryResolveDebugSite(Vector2 targetChart, float radius, float minDepth, bool ignoreStandoff, out Vector2 resolved, out string reason)
    {
        if (_placement.IsClear(targetChart, radius, minDepth, in _settings, _published.AsSpan(0, _count),
            _lastPlayerChart, _lastBoatChart, !ignoreStandoff, out reason))
        {
            resolved = targetChart;
            return true;
        }
        for (int ring = 1; ring <= DebugSearchRings; ring++)
        {
            float offset = ring * Mathf.Max(36f, radius * 0.85f);
            for (int dir = 0; dir < DebugSearchDirections; dir++)
            {
                float a = dir * (Mathf.Tau / DebugSearchDirections);
                Vector2 candidate = targetChart + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * offset;
                if (_placement.IsClear(candidate, radius, minDepth, in _settings, _published.AsSpan(0, _count),
                    _lastPlayerChart, _lastBoatChart, !ignoreStandoff, out _))
                {
                    resolved = candidate;
                    reason = "";
                    return true;
                }
            }
        }
        resolved = default;
        return false;
    }

    private int SpawnClusterNear(Vector2 anchorChart, Vector2 bandAxis, float stormWeight, bool checkStandoff, bool motherStyle, int maxNew)
    {
        int spawned = 0;
        if (motherStyle)
        {
            bool allowMajor = CountMajor() < _settings.MaxMajorActive;
            var mainTier = allowMajor && _random.NextDouble() < Mathf.Lerp(0.35f, 0.72f, stormWeight)
                ? (_random.NextDouble() < 0.25d ? WhirlpoolTier.ExtraLarge : WhirlpoolTier.Large)
                : WhirlpoolTier.Medium;
            var mainSpec = _settings.Tier(mainTier);
            float mainRadius = mainSpec.DiameterMeters.Sample(_random.NextDouble()) * 0.5f;
            if (!TryResolveDebugSite(anchorChart, mainRadius, mainSpec.MinimumChartDepthMeters, !checkStandoff, out Vector2 mainPos, out _))
                return 0;
            AddLive(mainTier, mainPos, mainRadius, bandAxis);
            PublishCurrent();
            spawned++;

            int satellites = Math.Min(maxNew - 1, _random.Next(2, 5));
            float baseAngle = Range(0f, Mathf.Tau);
            for (int s = 0; s < satellites && _count < WhirlpoolSettings.HardSlotLimit; s++)
            {
                var subTier = _random.NextDouble() < 0.35d ? WhirlpoolTier.Medium : WhirlpoolTier.Small;
                var subSpec = _settings.Tier(subTier);
                float subRadius = subSpec.DiameterMeters.Sample(_random.NextDouble()) * 0.5f;
                float dist = mainRadius + subRadius + _settings.PairSeparationMeters + Range(12f, 42f);
                float angle = baseAngle + s * (Mathf.Tau / satellites) + Range(-0.35f, 0.35f);
                Vector2 pos = mainPos + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * dist;
                if (_placement.IsClear(pos, subRadius, subSpec.MinimumChartDepthMeters, in _settings,
                    _published.AsSpan(0, _count), _lastPlayerChart, _lastBoatChart, checkStandoff, out _))
                {
                    AddLive(subTier, pos, subRadius, bandAxis);
                    PublishCurrent();
                    spawned++;
                }
            }
            return spawned;
        }

        Vector2 along = bandAxis.LengthSquared() > 1e-4f ? bandAxis.Normalized() : Vector2.Right;
        Vector2 across = new(-along.Y, along.X);
        int members = Math.Min(maxNew, _random.Next(3, 6));
        Vector2 cursor = anchorChart - along * (members * 26f);
        for (int k = 0; k < members && _count < WhirlpoolSettings.HardSlotLimit; k++)
        {
            var tier = _random.NextDouble() < 0.42d ? WhirlpoolTier.Medium : WhirlpoolTier.Small;
            var spec = _settings.Tier(tier);
            float radius = spec.DiameterMeters.Sample(_random.NextDouble()) * 0.5f;
            Vector2 pos = cursor + across * Range(-28f, 28f);
            if (_placement.IsClear(pos, radius, spec.MinimumChartDepthMeters, in _settings,
                _published.AsSpan(0, _count), _lastPlayerChart, _lastBoatChart, checkStandoff, out _))
            {
                AddLive(tier, pos, radius, along);
                PublishCurrent();
                spawned++;
            }
            cursor += along * (radius * 2f + _settings.PairSeparationMeters + Range(16f, 38f));
        }
        return spawned;
    }

    private int AddLive(WhirlpoolTier tier, Vector2 center, float radius, Vector2 currentHeading)
    {
        var spec = _settings.Tier(tier);
        float angle = Range(0f, Mathf.Tau);
        float ellipticity = spec.Ellipticity.Sample(_random.NextDouble());
        float aspect = 1f - ellipticity;
        float spin = _random.Next(2) == 0 ? 1f : -1f;
        int arms = _random.Next(spec.MinimumArms, spec.MaximumArms + 1);
        Vector2 driftDir = currentHeading.LengthSquared() > 1e-4f
            ? currentHeading.Normalized().Rotated(Range(-0.45f, 0.45f))
            : Vector2.Right.Rotated(Range(0f, Mathf.Tau));
        float driftSpeed = _settings.DriftSpeedMetersPerSecond * (tier >= WhirlpoolTier.Large ? 0.55f : 1f);

        int idx = _count++;
        _live[idx] = new LiveWhirlpool
        {
            Id = _nextId++,
            Tier = tier,
            Center = center,
            DriftVelocity = driftDir * driftSpeed,
            OuterRadius = radius,
            CoreRatio = spec.CoreRadiusRatio,
            BaseDepth = spec.DepthMeters.Sample(_random.NextDouble()),
            BaseRimHeight = spec.RimHeightMeters.Sample(_random.NextDouble()),
            BaseSwirlSpeed = spec.SwirlSpeedMps.Sample(_random.NextDouble()),
            BaseRadialSpeed = spec.RadialSpeedMps.Sample(_random.NextDouble()),
            SpinSign = spin,
            EllipseCos = Mathf.Cos(angle),
            EllipseSin = Mathf.Sin(angle),
            InvAspect = 1f / aspect,
            ArmCount = arms,
            SeedFraction = (float)(_random.NextDouble() * 0.995d),
            BaseFoamIntensity = spec.FoamIntensity,
            WaveDamping = spec.WaveDamping,
            BaseMistIntensity = spec.MistIntensity,
            DebrisCount = spec.DebrisCount,
            AudioRangeMeters = spec.AudioRangeMeters,
            HazardSeverity = spec.HazardSeverity,
            Age = 0.05f,
            SpinUp = spec.SpinUpSeconds.Sample(_random.NextDouble()),
            Sustain = spec.SustainSeconds.Sample(_random.NextDouble()),
            SpinDown = spec.SpinDownSeconds.Sample(_random.NextDouble()),
            Phase = Range(0f, Mathf.Tau),
            Strength = 0.01f,
            Retiring = false,
        };
        return idx;
    }

    private void PublishCurrent()
    {
        for (int i = 0; i < _count; i++) _published[i] = BuildSlot(in _live[i]);
        _ocean.PublishWhirlpools(_published.AsSpan(0, _count));
    }

    private WhirlpoolSlot BuildSlot(in LiveWhirlpool wp)
    {
        float strength = Mathf.Clamp(wp.Strength * _settings.StrengthMultiplier, 0f, 1f);
        return new WhirlpoolSlot(
            wp.Id,
            wp.Tier,
            wp.Center.X,
            wp.Center.Y,
            wp.OuterRadius,
            wp.CoreRatio,
            wp.BaseDepth * _settings.DepthMultiplier,
            wp.BaseRimHeight * _settings.DepthMultiplier,
            strength,
            wp.Phase,
            wp.EllipseCos,
            wp.EllipseSin,
            wp.InvAspect,
            wp.ArmCount,
            wp.SeedFraction,
            wp.SpinSign * wp.BaseSwirlSpeed * _settings.FlowMultiplier,
            wp.BaseRadialSpeed * _settings.FlowMultiplier,
            wp.BaseFoamIntensity * _settings.FoamMultiplier,
            wp.WaveDamping,
            wp.BaseMistIntensity * _config.MistIntensityMultiplier,
            wp.AudioRangeMeters,
            wp.HazardSeverity);
    }

    private int CountMajor()
    {
        int count = 0;
        for (int i = 0; i < _count; i++)
            if (WhirlpoolSettings.IsMajor(_live[i].Tier)) count++;
        return count;
    }

    private float Range(float min, float max) => min + (max - min) * (float)_random.NextDouble();

    private static int HashSeed(ulong value)
    {
        value = unchecked((value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94d049bb133111ebUL);
        return unchecked((int)(value ^ (value >> 31)));
    }
}
