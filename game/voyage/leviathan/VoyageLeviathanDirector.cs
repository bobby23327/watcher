using Godot;
using System;
using Watcher.Domain.Investigation;
using Watcher.Domain.Voyage;

internal sealed class VoyageLeviathanDirector : ILeviathanController, ILeviathanWorldQuery
{
    private const int MaxSplashBursts = 12;
    private const float RingWaveMaxRadiusMeters = 310f;
    private const float RingWaveTroughRatio = 0.44f;
    private const float RingWaveSteepness = 0.86f;
    private const float RingWaveBoost = 0.56f;
    private const float RingWaveHazardSeverity = 1.25f;
    private const float RingWaveAudioRangeMeters = 620f;
    private const float RingWavePhaseRate = 0.28f;
    private const float RingWavePhaseSpeedFactor = 0.015f;
    private const float RingWaveOuterFadeStart = 0.45f;
    private const float DeadCalmDecayRate = 2.6f;
    private const float SurfaceVocalHeightMeters = -2.5f;
    private const float SurfaceBreathDepthMeters = 12f;
    private const float ImpactShockRangeMeters = 72f;
    private const float SurgeImpulseSpeedMps = 6.2f;
    private const float SearchHalfArcRad = 1.25f;
    private const string FactTowerAwake = "evac.tower-awake";
    private const string FactCoreLegacy = "evac.core-legacy";
    private const string FactCoreKittiwake = "evac.core-kittiwake";
    private const string FactCoreSpit = "evac.core-spit";
    private const string FactWarningSent = "evac.warning-sent";

    private struct LiveRingWave
    {
        public ulong Id;
        public Vector2 Center;
        public float InitialRadius;
        public float Radius;
        public float BaseHalfThickness;
        public float BaseHeight;
        public float SpeedMps;
        public float SeedFraction;
        public float Age;
        public float Phase;
        public float CalmFade;
    }

    private readonly Ocean _ocean;
    private readonly WatchStation _station;
    private readonly SurveyBoat _boat;
    private readonly PatrolPlayer _player;
    private readonly BoatWindscreen _windscreen;
    private readonly Func<InvestigationJournal> _journalProvider;
    private readonly LeviathanPlacement _placement;
    private readonly Func<Vector2, float> _depthAtChart;
    private readonly VoyageLeviathanAudio _audio;
    private readonly Random _siteRandom;
    private readonly LeviathanSimulation _simulation;
    private readonly LeviathanEvent[] _stepEvents = new LeviathanEvent[LeviathanSimulation.MaxEventsPerStep];
    private readonly LeviathanAgentView[] _views = new LeviathanAgentView[LeviathanSettings.HardBeastLimit];
    private readonly LiveRingWave[] _rings = new LiveRingWave[RingWaveSettings.HardSlotLimit];
    private readonly RingWaveSlot[] _publishedRings = new RingWaveSlot[RingWaveSettings.HardSlotLimit];
    private readonly LeviathanSplashBurst[] _bursts = new LeviathanSplashBurst[MaxSplashBursts];
    private readonly Vector2 _watchChart;

    private LeviathanConfig _config;
    private LeviathanSettings _settings;
    private int _ringCount;
    private int _burstCount;
    private int _viewCount;
    private ulong _nextRingId = 1;
    private ulong _nextBurstId = 1;
    private ulong _surgeImpulseSerial = 0x4C45_5649_0000_0001UL;
    private Vector2 _origin;
    private Vector2 _lastPlayerChart;
    private Vector2 _lastObserverHeading = Vector2.Down;
    private float _activeMinutesSinceLit;
    private float _lastWaveClock;
    private bool _beaconLitSticky;
    private bool _breatheOnNextNearSurfaceCall;
    private bool _released;

    internal VoyageLeviathanDirector(
        VoyageSeaModuleContext context,
        LeviathanPlacement placement,
        VoyageLeviathanAudio audio,
        ulong seed,
        LeviathanConfig config)
    {
        ArgumentNullException.ThrowIfNull(context);
        _ocean = context.Sea ?? throw new ArgumentNullException(nameof(context));
        _station = context.Station ?? throw new ArgumentNullException(nameof(context));
        _boat = context.Boat ?? throw new ArgumentNullException(nameof(context));
        _player = context.Player ?? throw new ArgumentNullException(nameof(context));
        _windscreen = context.Windscreen;
        _journalProvider = () => context.Runtime.Investigation;
        _placement = placement ?? throw new ArgumentNullException(nameof(placement));
        _depthAtChart = context.SampleChartDepth ?? throw new ArgumentNullException(nameof(context));
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));
        _watchChart = new(context.Chart.HomeBerth.Boat.X, context.Chart.HomeBerth.Boat.Z);
        _siteRandom = new Random(HashSeed(seed ^ 0x517cc1b727220a95UL));
        _config = config ?? LeviathanConfig.LoadDefault();
        _settings = _config.ToSettings();
        _simulation = new LeviathanSimulation(in _settings, seed);
        _ocean.SetRingWaveOpticalParameters(_config.OpticalParameters());
        _station.BeaconIgnitionStruck += OnBeaconIgnitionStruck;
        if (_boat.DeckDevices != null) _boat.DeckDevices.HornSounded += OnHornSounded;
    }

    public LeviathanConfig Config => _config;
    public bool AutoSpawnEnabled
    {
        get => _simulation.AutoScheduleEnabled;
        set => _simulation.AutoScheduleEnabled = value;
    }
    public bool BypassLighthouse { get; set; }
    public int? ForcedBeastCount { get; set; }
    public bool IsUnlocked => _simulation.Escalation.Unlocked;
    public int ActiveBeastCount => _simulation.ActiveCount;
    public int TargetBeastCount => _simulation.Escalation.TargetBeastCount;
    public int ActiveRingWaveCount => _ringCount;
    public float Escalation01 => _simulation.Escalation.Escalation01;
    internal ReadOnlySpan<LeviathanAgentView> Views => _views.AsSpan(0, _viewCount);
    internal ReadOnlySpan<RingWaveSlot> PublishedRings => _publishedRings.AsSpan(0, _ringCount);
    internal ReadOnlySpan<LeviathanSplashBurst> ActiveBursts => _bursts.AsSpan(0, _burstCount);
    internal event Action<LeviathanEvent> EventOccurred;

    public void ApplyConfig(LeviathanConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var next = config.ToSettings();
        _config = config;
        _settings = next;
        _simulation.ApplySettings(in next);
        _ocean.SetRingWaveOpticalParameters(config.OpticalParameters());
        if (_ringCount > 0) PublishRings();
    }

    internal void Step(float delta, float envDelta, in VoyageSeaModuleFrame frame)
    {
        _origin = frame.Origin;
        _lastPlayerChart = frame.PlayerChart;
        _lastObserverHeading = frame.ObserverHeading.LengthSquared() > 1e-4f ? frame.ObserverHeading.Normalized() : Vector2.Down;
        _lastWaveClock = frame.WaveClock;
        bool deadCalm = frame.AnomalyWeight >= 0.10f;

        var progression = BuildProgression(delta, frame.SquallWeight, frame.WindSpeedMps, deadCalm);
        var stepInput = BuildStepInput(delta, envDelta, in frame, deadCalm, in progression);
        _simulation.Step(in stepInput, this, _stepEvents, out int eventCount);
        _viewCount = _simulation.CopyViews(_views);

        for (int i = 0; i < eventCount; i++)
            HandleEvent(in _stepEvents[i], in frame);

        AdvanceRings(envDelta, deadCalm);
        PruneExpiredBursts(frame.WaveClock);
        PublishRings();
    }

    public bool TrySpawnActionAtWorld(LeviathanActionKind action, Vector2 worldXz, Vector2 headingDir, Vector2 targetWorldXz,
        bool ignoreClearance, out ulong beastId, out string reason)
    {
        beastId = 0;
        if (!worldXz.IsFinite() || !targetWorldXz.IsFinite())
        {
            reason = "生成坐标无效";
            return false;
        }
        Vector2 chartPos = worldXz + _origin;
        Vector2 targetChart = targetWorldXz + _origin;
        Vector2 dir = headingDir.LengthSquared() > 1e-4f ? headingDir.Normalized() : Vector2.Right;
        if (!ignoreClearance && !_placement.IsWaterSafe(chartPos, _config.MinWaterDepthMeters, _config, out reason))
            return false;

        if (!IsUnlocked)
        {
            BypassLighthouse = true;
            var warmup = BuildProgression(0f, 0.35f, 10f, deadCalm: false);
            var warmInput = new LeviathanStepInput(0f, 0f, _lastPlayerChart.X, _lastPlayerChart.Y,
                dir.X, dir.Y, 0f, 0f, false, _lastPlayerChart.X, _lastPlayerChart.Y, false,
                0f, 0f, 1f, 0f, false, warmup);
            _simulation.Step(in warmInput, this, _stepEvents, out _);
        }

        if (!_simulation.TryForceAction(action, chartPos.X, chartPos.Y, dir.X, dir.Y, targetChart.X, targetChart.Y,
            bypassGuards: true, out beastId))
        {
            reason = "无法生成指定巨兽动作（当前静海或槽位受限）";
            return false;
        }
        _viewCount = _simulation.CopyViews(_views);
        reason = "";
        return true;
    }

    internal bool TrySampleFalseBottomDepth(Vector2 boatChart, out float depthMeters) =>
        _simulation.SampleUnderHullDepthOverride(boatChart.X, boatChart.Y, out depthMeters);

    internal bool IsBeastStalkingUnderHull(ulong beastId)
    {
        for (int i = 0; i < _viewCount; i++)
            if (_views[i].BeastId == beastId)
                return _views[i].Action == LeviathanActionKind.UnderHullStalk;
        return false;
    }

    internal bool HasActiveBeastWithin(Vector2 chartPos, float maxDistanceMeters)
    {
        float maxSq = maxDistanceMeters * maxDistanceMeters;
        for (int i = 0; i < _viewCount; i++)
        {
            float dx = _views[i].ChartX - chartPos.X;
            float dz = _views[i].ChartZ - chartPos.Y;
            if (dx * dx + dz * dz <= maxSq) return true;
        }
        return false;
    }

    public void ClearAll()
    {
        _simulation.ClearAll();
        _viewCount = 0;
        _ringCount = 0;
        _burstCount = 0;
        _breatheOnNextNearSurfaceCall = false;
        _ocean.ClearRingWaves();
    }

    public void Reset(ulong? newSeed = null)
    {
        _activeMinutesSinceLit = 0f;
        _beaconLitSticky = false;
        _breatheOnNextNearSurfaceCall = false;
        _ringCount = 0;
        _burstCount = 0;
        _viewCount = 0;
        _simulation.Reset(newSeed);
        _ocean.ClearRingWaves();
    }

    internal void Release()
    {
        if (_released) return;
        _released = true;
        EventOccurred = null;
        if (GodotObject.IsInstanceValid(_station)) _station.BeaconIgnitionStruck -= OnBeaconIgnitionStruck;
        if (GodotObject.IsInstanceValid(_boat) && _boat.DeckDevices != null) _boat.DeckDevices.HornSounded -= OnHornSounded;
        ClearAll();
    }

    public string FormatStatus()
    {
        if (!IsUnlocked) return "休眠中（等待点亮灯塔后唤醒第 1 只）";
        int breaching = 0;
        for (int i = 0; i < _viewCount; i++)
            if (_views[i].Action == LeviathanActionKind.BreachSlam) breaching++;
        string mode = AutoSpawnEnabled ? "自动" : "手动";
        return $"活跃 {_viewCount}/{TargetBeastCount} 只（跃海 {breaching}）· 环浪 {_ringCount}/3 · 升阶 {Escalation01 * 100f:0}% · {mode}";
    }

    bool ILeviathanWorldQuery.IsWaterSafe(float chartX, float chartZ, float minDepthMeters) =>
        _placement.IsWaterSafe(new(chartX, chartZ), minDepthMeters, _config, out _);

    float ILeviathanWorldQuery.SampleWaterDepth(float chartX, float chartZ)
    {
        float d = _depthAtChart(new(chartX, chartZ));
        return float.IsFinite(d) ? d : 0f;
    }

    bool ILeviathanWorldQuery.TryPickDeepSite(float anchorX, float anchorZ, float minDist, float maxDist,
        float minDepth, float preferredBearingRad, out float outX, out float outZ)
    {
        if (minDist >= _settings.InauguralDistanceMeters.Min - 1f &&
            _placement.TryFindInauguralWatchHorizonSite(_watchChart, _lastPlayerChart, _lastObserverHeading,
                _config, _siteRandom, out Vector2 inauguralSite, out _))
        {
            float dist = inauguralSite.DistanceTo(new(anchorX, anchorZ));
            if (dist >= minDist && dist <= maxDist)
            {
                (outX, outZ) = (inauguralSite.X, inauguralSite.Y);
                return true;
            }
        }
        if (_placement.TryFindDeepSite(new(anchorX, anchorZ), minDist, maxDist, minDepth,
            preferredBearingRad, SearchHalfArcRad, _config, _siteRandom, out Vector2 site))
        {
            (outX, outZ) = (site.X, site.Y);
            return true;
        }
        outX = outZ = 0f;
        return false;
    }

    private LeviathanProgressionInput BuildProgression(float delta, float squallWeight, float windSpeedMps, bool deadCalm)
    {
        var journal = _journalProvider();
        bool towerAwake = journal != null && journal.Contains(FactTowerAwake);
        bool warningSent = journal != null && journal.Contains(FactWarningSent);
        int cores = CountCores(journal);
        bool towerWaking = _station.TowerWakeActive && !_beaconLitSticky;
        bool beaconLit = BypassLighthouse || !_config.RequireLighthouseLit || _beaconLitSticky
            || (!towerWaking && (_station.BeaconPowered || towerAwake)) || warningSent;

        if (beaconLit && !deadCalm && delta > 0f) _activeMinutesSinceLit += delta / 60f;
        float storm = Mathf.Clamp(squallWeight * 0.72f + Mathf.Clamp((windSpeedMps - 8f) / 18f, 0f, 1f) * 0.28f, 0f, 1f);
        var raw = new LeviathanProgressionInput(beaconLit, cores, cores >= 3 && !warningSent, warningSent,
            _activeMinutesSinceLit, storm, ForcedBeastCount);
        if (ForcedBeastCount == null && beaconLit && (_config.MinBeastCount > 1 || _config.MaxBeastCount < LeviathanSettings.HardBeastLimit))
        {
            int natural = LeviathanEscalationEvaluator.Evaluate(in _settings, in raw).TargetBeastCount;
            raw = raw with { DebugForcedCount = Math.Clamp(natural, _config.MinBeastCount, _config.MaxBeastCount) };
        }
        return raw;
    }

    private LeviathanStepInput BuildStepInput(float delta, float envDelta, in VoyageSeaModuleFrame frame,
        bool deadCalm, in LeviathanProgressionInput progression)
    {
        Vector2 boatFwd = BoatDrive.Forward(_boat.GlobalRotation.Y);
        float boatSpeed = _boat.VelocityXZ.Length();
        float engineNoise = _boat.Mooring == BoatMooring.Free
            ? Mathf.Clamp(Mathf.Abs(_boat.LeverPosition) * 0.85f + (boatSpeed / 14f) * 0.25f, 0f, 1f) : 0f;

        bool lightOn = _boat.DeckDevices?.Powered == true && _boat.Panel?.Searchlight != null;
        Vector2 lightOrigin = frame.BoatChart;
        Vector2 lightDir = boatFwd;
        if (lightOn)
        {
            var xf = _boat.Panel.Searchlight.GlobalTransform;
            lightOrigin = new Vector2(xf.Origin.X, xf.Origin.Z) + frame.Origin;
            Vector2 fwd = new(-xf.Basis.Z.X, -xf.Basis.Z.Z);
            if (fwd.LengthSquared() > 1e-4f) lightDir = fwd.Normalized();
        }
        return new LeviathanStepInput(delta, envDelta, frame.BoatChart.X, frame.BoatChart.Y,
            boatFwd.X, boatFwd.Y, boatSpeed, engineNoise, frame.Underway,
            frame.ObserverChart.X, frame.ObserverChart.Y, deadCalm,
            lightOrigin.X, lightOrigin.Y, lightDir.X, lightDir.Y, lightOn, progression);
    }

    private void HandleEvent(in LeviathanEvent ev, in VoyageSeaModuleFrame frame)
    {
        Vector2 pos = new(ev.ChartX, ev.ChartZ);
        AddEventBurst(in ev, pos, frame.WaveClock);
        TriggerEventAudio(in ev, pos, in frame);
        switch (ev.Kind)
        {
            case LeviathanEventKind.SplashdownImpact:
                SpawnRingWave(in ev);
                ApplySplashdownShockFeedback(pos, ev.Intensity, in frame);
                break;
            case LeviathanEventKind.TailSlapImpact:
                SpawnTailSlapRogueWave(in ev, in frame);
                break;
            case LeviathanEventKind.VortexFormed:
                SpawnBubbleNetWhirlpool(pos, in frame);
                break;
            case LeviathanEventKind.SurgeBlowMist:
                ApplyBlowMistToWindscreen(pos, in frame);
                break;
            case LeviathanEventKind.SurgeBoatImpact:
                ApplySurgeBoatImpact(in ev, in frame);
                break;
        }
        EventOccurred?.Invoke(ev);
    }

    private void AddEventBurst(in LeviathanEvent ev, Vector2 pos, float waveClock)
    {
        switch (ev.Kind)
        {
            case LeviathanEventKind.PreBreachBoil:
                AddBurst(pos, waveClock, 2.4f, 3.2f, MathF.Max(12f, ev.RadiusMeters), 0.85f, LeviathanBurstKind.PreBreachBoil);
                break;
            case LeviathanEventKind.BreachErupt:
                AddBurst(pos, waveClock, 3.2f, MathF.Max(14f, ev.SplashHeightMeters) * _config.BreachHeightMultiplier,
                    14f, 1.05f, LeviathanBurstKind.BreachErupt);
                break;
            case LeviathanEventKind.SplashdownImpact:
                AddBurst(pos, waveClock, 4.6f, MathF.Max(18f, ev.SplashHeightMeters), 20f,
                    Mathf.Clamp(ev.SplashIntensity * _config.SprayMultiplier, 0.5f, 1.8f), LeviathanBurstKind.SplashdownCrown);
                break;
            case LeviathanEventKind.TailSlapTelegraph:
                AddBurst(pos, waveClock, 1.7f, 2.6f, 10f, 0.65f, LeviathanBurstKind.PreBreachBoil);
                break;
            case LeviathanEventKind.TailSlapImpact:
                AddBurst(pos, waveClock, 2.8f, MathF.Max(12f, ev.SplashHeightMeters), 12f, 1.0f, LeviathanBurstKind.TailSlap);
                break;
            case LeviathanEventKind.BubbleNetStart:
                AddBurst(pos, waveClock, 3.6f, 2.8f, MathF.Max(18f, ev.RadiusMeters * 0.55f), 0.85f, LeviathanBurstKind.BubbleNet);
                break;
            case LeviathanEventKind.SurgeBlowMist:
                AddBurst(pos, waveClock, 2.1f, 7.5f, 5.5f, 0.90f, LeviathanBurstKind.BlowMist);
                break;
        }
    }

    private void TriggerEventAudio(in LeviathanEvent ev, Vector2 pos, in VoyageSeaModuleFrame frame)
    {
        if (ev.Kind == LeviathanEventKind.DistantVocalCall)
        {
            TriggerDistantVocalCall(in ev, pos, in frame);
            return;
        }

        LeviathanAudioEvent? primary = ev.Kind switch
        {
            LeviathanEventKind.Awakened => new(LeviathanAudioCue.DistantVocalCall, pos, -6f, ev.Intensity, 980f),
            LeviathanEventKind.PreBreachBoil => new(LeviathanAudioCue.PreBreachBoil, pos, -2.5f, ev.Intensity, 520f),
            LeviathanEventKind.BreachErupt => new(LeviathanAudioCue.BreachErupt, pos, 4f, ev.Intensity, 680f),
            LeviathanEventKind.SplashdownImpact => new(LeviathanAudioCue.SplashdownImpact, pos, 2f, ev.Intensity, 860f),
            LeviathanEventKind.TailSlapTelegraph => new(LeviathanAudioCue.PreBreachBoil, pos, -3f, ev.Intensity, 460f),
            LeviathanEventKind.TailSlapImpact => new(LeviathanAudioCue.TailSlap, pos, 1.5f, ev.Intensity, 680f),
            LeviathanEventKind.BubbleNetStart => new(LeviathanAudioCue.PreBreachBoil, pos, -4f, ev.Intensity, 500f),
            LeviathanEventKind.SurgeBlowMist => new(LeviathanAudioCue.BlowExhale, pos, 2f, ev.Intensity, 440f),
            LeviathanEventKind.DeterredByLight or LeviathanEventKind.DeterredByHorn =>
                new(LeviathanAudioCue.DistantVocalCall, pos, -4f, 0.85f, 820f),
            _ => null,
        };
        if (primary is { } cue) _audio.TriggerCue(in cue, frame.Origin, _ocean.MeanVoyageSurfaceLevelAtChart(cue.ChartPosition));
        TriggerFollowupAudio(in ev, pos, in frame);
    }

    private void TriggerFollowupAudio(in LeviathanEvent ev, Vector2 pos, in VoyageSeaModuleFrame frame)
    {
        LeviathanAudioEvent? followup = ev.Kind switch
        {
            LeviathanEventKind.BreachErupt =>
                new(LeviathanAudioCue.DistantVocalCall, pos, 10f, Mathf.Clamp(ev.Intensity * 0.92f, 0.65f, 1f), 920f),
            LeviathanEventKind.TailSlapTelegraph => new(LeviathanAudioCue.DistantVocalCall, pos, -5f, 0.55f, 760f),
            LeviathanEventKind.BubbleNetStart => new(LeviathanAudioCue.DistantVocalCall, pos, -6.5f, 0.70f, 860f),
            LeviathanEventKind.SurgeBlowMist => new(LeviathanAudioCue.DistantVocalCall, pos, 3.5f, 0.78f, 760f),
            LeviathanEventKind.DeterredByLight or LeviathanEventKind.DeterredByHorn =>
                new(LeviathanAudioCue.BlowExhale, pos, 1f, 0.70f, 400f),
            _ => null,
        };
        if (followup is { } cue) _audio.TriggerCue(in cue, frame.Origin, _ocean.MeanVoyageSurfaceLevelAtChart(cue.ChartPosition));
    }

    private void TriggerDistantVocalCall(in LeviathanEvent ev, Vector2 pos, in VoyageSeaModuleFrame frame)
    {
        foreach (ref readonly var view in Views)
        {
            if (view.BeastId != ev.BeastId) continue;
            float height = view.HeightMeters;
            if (height >= SurfaceVocalHeightMeters)
            {
                TriggerAudio(LeviathanAudioCue.DistantVocalCall, pos, MathF.Max(2.5f, height + 2.5f), ev.Intensity, 760f, in frame);
                return;
            }

            TriggerAudio(LeviathanAudioCue.DistantVocalCall, pos, MathF.Min(-4.5f, height), ev.Intensity, 760f, in frame);
            if (height >= -SurfaceBreathDepthMeters)
            {
                if (_breatheOnNextNearSurfaceCall)
                    TriggerAudio(LeviathanAudioCue.BlowExhale, pos, 2f, 0.65f, 440f, in frame);
                _breatheOnNextNearSurfaceCall = !_breatheOnNextNearSurfaceCall;
            }
            return;
        }
        throw new InvalidOperationException($"Leviathan vocal call refers to missing beast {ev.BeastId}.");
    }

    private void SpawnRingWave(in LeviathanEvent ev)
    {
        int slotIndex = _ringCount < RingWaveSettings.HardSlotLimit ? _ringCount++ : FindOldestRingIndex();
        float initialR = ev.RadiusMeters > 1f ? ev.RadiusMeters : LeviathanSettings.SplashdownInitialRadiusMeters;
        _rings[slotIndex] = new LiveRingWave
        {
            Id = _nextRingId++,
            Center = new(ev.ChartX, ev.ChartZ),
            InitialRadius = initialR,
            Radius = initialR,
            BaseHalfThickness = Mathf.Clamp(ev.WaveHalfThicknessMeters > 1f ? ev.WaveHalfThicknessMeters : 11f, 6f, 26f),
            BaseHeight = Mathf.Clamp(ev.WaveHeightMeters > 0.5f ? ev.WaveHeightMeters : 5.2f, 0.8f, 9.8f),
            SpeedMps = Mathf.Clamp(ev.WaveSpeedMps > 2f ? ev.WaveSpeedMps : 15f, 8f, 22f),
            SeedFraction = Mathf.Clamp(ev.SeedFraction, 0f, 0.995f),
            Age = 0.02f,
            Phase = ev.SeedFraction * Mathf.Tau,
            CalmFade = 1f,
        };
    }

    private void AdvanceRings(float envDelta, bool deadCalm)
    {
        if (envDelta <= 0f || _ringCount == 0) return;
        int write = 0;
        for (int i = 0; i < _ringCount; i++)
        {
            var r = _rings[i];
            r.Age += envDelta;
            r.Radius += r.SpeedMps * envDelta;
            r.Phase += envDelta * (RingWavePhaseRate + RingWavePhaseSpeedFactor * r.SpeedMps);
            if (r.Phase > Mathf.Tau * 64f) r.Phase -= Mathf.Tau * 64f;
            if (deadCalm) r.CalmFade = Mathf.Max(0f, r.CalmFade - envDelta * DeadCalmDecayRate);
            if (r.Radius >= RingWaveMaxRadiusMeters || r.CalmFade <= 0.002f) continue;
            _rings[write++] = r;
        }
        _ringCount = write;
    }

    private void PublishRings()
    {
        if (_ringCount == 0)
        {
            _ocean.ClearRingWaves();
            return;
        }
        for (int i = 0; i < _ringCount; i++)
        {
            ref readonly var r = ref _rings[i];
            float progress = Mathf.Clamp((r.Radius - r.InitialRadius) / (RingWaveMaxRadiusMeters - r.InitialRadius), 0f, 1f);
            float spread = MathF.Sqrt(r.InitialRadius / MathF.Max(r.Radius, r.InitialRadius));
            float outerFade = 1f - Mathf.SmoothStep(RingWaveOuterFadeStart, 1f, progress);
            outerFade *= outerFade;
            float strength = Mathf.SmoothStep(0f, 0.35f, r.Age) * r.CalmFade * outerFade;
            float height = r.BaseHeight * spread;
            float thickness = r.BaseHalfThickness * (1f + 0.45f * progress);
            float crater = 3.2f * (1f - Mathf.SmoothStep(0.18f, 1.45f, r.Age));
            float boil = Mathf.SmoothStep(0.06f, 0.42f, r.Age) * (1f - Mathf.SmoothStep(1.4f, 4.6f, r.Age));
            _publishedRings[i] = new RingWaveSlot(r.Id, r.Center.X, r.Center.Y, r.Radius, thickness, height,
                height * RingWaveTroughRatio, strength, r.Phase, r.SeedFraction, RingWaveSteepness, r.SpeedMps,
                Mathf.Clamp(_config.FoamMultiplier, 0f, 4f), Mathf.Clamp(_config.SprayMultiplier, 0f, 4f),
                boil, crater, RingWaveBoost, RingWaveHazardSeverity, RingWaveAudioRangeMeters);
        }
        _ocean.PublishRingWaves(_publishedRings.AsSpan(0, _ringCount));
    }

    private void AddBurst(Vector2 chartPos, float waveClock, float duration, float peakHeight, float baseRadius,
        float intensity, LeviathanBurstKind kind)
    {
        int idx = _burstCount < MaxSplashBursts ? _burstCount++ : FindOldestBurstIndex();
        _bursts[idx] = new LeviathanSplashBurst(_nextBurstId++, chartPos, waveClock, duration, peakHeight,
            baseRadius, Mathf.Clamp(intensity, 0.05f, 2f), (int)kind);
    }

    private void PruneExpiredBursts(float waveClock)
    {
        int write = 0;
        for (int i = 0; i < _burstCount; i++)
        {
            float elapsed = waveClock - _bursts[i].StartClock;
            if (elapsed >= 0f && elapsed < _bursts[i].DurationSeconds) _bursts[write++] = _bursts[i];
        }
        _burstCount = write;
    }

    private void SpawnTailSlapRogueWave(in LeviathanEvent ev, in VoyageSeaModuleFrame frame)
    {
        if (_ocean.RogueWaveController is not { } rw) return;
        Vector2 local = new Vector2(ev.ChartX, ev.ChartZ) - frame.Origin;
        Vector2 dir = new Vector2(ev.DirX, ev.DirZ).Normalized();
        if (!rw.TrySpawnAtWorld(RogueWaveTier.FreakWave, local, dir, ignoreClearance: false, out _, out _))
            rw.TrySpawnAtWorld(RogueWaveTier.CrossSwell, local, dir, ignoreClearance: false, out _, out _);
    }

    private void SpawnBubbleNetWhirlpool(Vector2 chartPos, in VoyageSeaModuleFrame frame)
    {
        if (_ocean.WhirlpoolController is not { } wp) return;
        var tier = Escalation01 > 0.60f ? WhirlpoolTier.Large : WhirlpoolTier.Medium;
        wp.TrySpawnAtWorld(tier, chartPos - frame.Origin, ignoreStandoff: true, out _, out _);
    }

    private void ApplySplashdownShockFeedback(Vector2 impactChart, float intensity, in VoyageSeaModuleFrame frame)
    {
        float dist = impactChart.DistanceTo(frame.BoatChart);
        if (dist > ImpactShockRangeMeters) return;
        float factor = (1f - Mathf.SmoothStep(16f, ImpactShockRangeMeters, dist)) * Mathf.Clamp(intensity, 0.4f, 1.2f);
        if (factor <= 0.05f) return;
        _player.FeelBowImpact(Mathf.Clamp(factor * 0.72f, 0.18f, 0.85f));
        if (frame.Piloting) _player.FeelHelmKick(Mathf.Clamp(factor * 0.55f, 0.15f, 0.75f));
    }

    private void ApplyBlowMistToWindscreen(Vector2 sourceChart, in VoyageSeaModuleFrame frame)
    {
        if (_windscreen == null || sourceChart.DistanceTo(frame.BoatChart) > 36f) return;
        float seaY = _ocean.MeanVoyageSurfaceLevelAtChart(sourceChart);
        Vector3 localOrigin = new(sourceChart.X - frame.Origin.X, seaY + 2.0f, sourceChart.Y - frame.Origin.Y);
        Vector3 toBoat = (_boat.GlobalPosition + Vector3.Up * 1.4f - localOrigin).Normalized();
        _windscreen.Splash(localOrigin, toBoat * 8f + Vector3.Up * 2.5f, 0.82f);
    }

    private void ApplySurgeBoatImpact(in LeviathanEvent ev, in VoyageSeaModuleFrame frame)
    {
        Vector2 away = frame.BoatChart - new Vector2(ev.ChartX, ev.ChartZ);
        Vector2 push = away.LengthSquared() > 0.25f ? away.Normalized() : new Vector2(-ev.DirZ, ev.DirX);
        Vector3 deltaVel = new(push.X * SurgeImpulseSpeedMps, 1.6f, push.Y * SurgeImpulseSpeedMps);
        Vector3 hitPos = _boat.GlobalPosition + new Vector3(-push.X, -0.4f, -push.Y) * 1.4f;
        _boat.ApplyHazardImpulse(_surgeImpulseSerial++, deltaVel, hitPos, stall: true);
        _player.FeelBowImpact(0.88f);
        if (frame.Piloting) _player.FeelHelmKick(0.92f);
        _windscreen?.Splash(hitPos + Vector3.Up * 1.8f, deltaVel * 0.9f + Vector3.Up * 3.2f, 0.95f);
    }

    private void TriggerAudio(LeviathanAudioCue cue, Vector2 chartPos, float altitude, float intensity, float range,
        in VoyageSeaModuleFrame frame) =>
        _audio.TriggerCue(new(cue, chartPos, altitude, intensity, range), frame.Origin, _ocean.MeanVoyageSurfaceLevelAtChart(chartPos));

    private void OnBeaconIgnitionStruck() => _beaconLitSticky = true;

    private void OnHornSounded(Vector3 worldPos)
    {
        Vector2 chart = new Vector2(worldPos.X, worldPos.Z) + _origin;
        _simulation.NotifyHornPulse(chart.X, chart.Y, 1f);
    }

    private static int CountCores(InvestigationJournal journal)
    {
        if (journal == null) return 0;
        int count = 0;
        if (journal.Contains(FactCoreLegacy)) count++;
        if (journal.Contains(FactCoreKittiwake)) count++;
        if (journal.Contains(FactCoreSpit)) count++;
        return count;
    }

    private int FindOldestRingIndex()
    {
        int oldest = 0;
        for (int i = 1; i < _ringCount; i++)
            if (_rings[i].Age > _rings[oldest].Age) oldest = i;
        return oldest;
    }

    private int FindOldestBurstIndex()
    {
        int oldest = 0;
        for (int i = 1; i < _burstCount; i++)
            if (_bursts[i].StartClock < _bursts[oldest].StartClock) oldest = i;
        return oldest;
    }

    private static int HashSeed(ulong value)
    {
        value = unchecked((value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94d049bb133111ebUL);
        return unchecked((int)(value ^ (value >> 31)));
    }
}
