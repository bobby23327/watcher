using System;
using System.Numerics;

namespace Watcher.Domain.Voyage;

public sealed class LeviathanSimulation
{
    public const int MaxEventsPerStep = LeviathanSettings.HardBeastLimit * 3 + 3;
    public const ulong DefaultSeed = 0x47B1279FC6DE0A35UL;
    private const float PathProbeSpacingMeters = 6f;
    private const int MaxPathProbes = 24;
    private const float SiteRetrySeconds = 1.5f;
    private const float PlanRetrySeconds = 0.75f;
    private const float SpawnBearingStride = 2.3999632f;
    private const float PatrolTurnRadiansPerSecond = 0.65f;
    private const float MaxEngineApproachSpeedGain = 0.15f;
    private const float SplashdownPhaseSeconds = 0.16f;
    private const float MinimumTailSlapDistance = 32f;
    private const float SurgeMistRadiusMeters = 24f;
    private const float SurgeImpactRadiusMeters = 10f;
    private const float SurgeRunoutMeters = 22f;
    private const float MaxAttackLeadMeters = 2f * SurgeRunoutMeters;
    private const float MaxSurgeApproachMeters = 180f;
    // Allow for lead and runout at full approach range, with one extra probe for rounding.
    private const int MaxSurgePathProbes = 1 + (int)((MaxSurgeApproachMeters + MaxAttackLeadMeters + SurgeRunoutMeters)
        / PathProbeSpacingMeters);
    private const float StalkSpeedMps = 16f;
    private const float StalkApproachLimitSeconds = 14f;
    private const float ComboEscalationThreshold = 2f / 3f;
    private const float VisibleDepthMeters = 9f;
    private const float InitialCooldownFractionScale = 0.2f;
    private const float FirstCallMinimumDelaySeconds = 2.5f;
    private const float FirstCallDelaySpreadSeconds = 4f;
    private const float BaseVocalCallIntensity = 0.58f;
    private const float VocalCallAggressionGain = 0.25f;

    private readonly Agent[] _agents = new Agent[LeviathanSettings.HardBeastLimit];
    private LeviathanSettings _settings;
    private ILeviathanWorldQuery? _world;
    private LeviathanStepInput _input;
    private Vector2 _boat;
    private Vector2 _observer;
    private Vector2 _boatHeading;
    private ulong _seed;
    private ulong _randomState;
    private ulong _lastId;
    private int _turn;
    private int _attackTurn;
    private double _clock;
    private double _envClock;
    private double _lastAttackAt = double.NegativeInfinity;
    private double _lastEruptionAt = double.NegativeInfinity;
    private double _lastSplashdownAt = double.NegativeInfinity;
    private double _nextSiteCheckAt;
    private double _nextPlanCheckAt;
    private double _nextCallAt;
    private bool _observedProgression;
    private bool _beaconWasLit;
    private bool _inauguralPending;
    private bool _inauguralPresented;

    public LeviathanSimulation(ulong seed = DefaultSeed) : this(LeviathanSettings.Default, seed) { }

    public LeviathanSimulation(in LeviathanSettings settings, ulong seed = DefaultSeed)
    {
        ApplySettings(in settings);
        Reset(seed);
    }

    public int ActiveCount { get; private set; }
    public LeviathanEscalationState Escalation { get; private set; }
    public bool AutoScheduleEnabled { get; set; } = true;

    /// <summary>Supply MaxEventsPerStep event slots while unlocked. Times are simulation seconds since Reset.</summary>
    public void Step(in LeviathanStepInput input, ILeviathanWorldQuery world, Span<LeviathanEvent> outEvents,
        out int eventCount)
    {
        ArgumentNullException.ThrowIfNull(world);
        input.Validate();
        var progression = input.Progression;
        var escalation = LeviathanEscalationEvaluator.EvaluateValidated(in _settings, in progression);
        if (escalation.Unlocked && outEvents.Length < MaxEventsPerStep)
            throw new ArgumentException($"An unlocked step requires {MaxEventsPerStep} event slots.", nameof(outEvents));
        UpdateFrame(in input, world, in escalation);
        eventCount = 0;
        if (!escalation.Unlocked)
        {
            ClearAll();
            return;
        }

        var events = new EventWriter(outEvents);
        AdvancePopulation(ref events);
        if (AutoScheduleEnabled)
        {
            Populate(ref events);
            ScheduleAttack(ref events);
            ScheduleVocalCall(ref events);
        }
        eventCount = events.Count;
    }

    public int CopyViews(Span<LeviathanAgentView> dest)
    {
        if (dest.Length < ActiveCount) throw new ArgumentException("The span must hold all active beasts.", nameof(dest));
        for (int i = 0; i < ActiveCount; i++) dest[i] = AgentView(in _agents[i]);
        return ActiveCount;
    }

    /// <summary>Places an available beast at a safe chart point using the latest step's world query.</summary>
    public bool TryForceAction(LeviathanActionKind kind, float chartX, float chartZ, float dirX, float dirZ,
        float seaTargetX, float seaTargetZ, out ulong beastId) =>
        TryForceAction(kind, chartX, chartZ, dirX, dirZ, seaTargetX, seaTargetZ, bypassGuards: false, out beastId);

    /// <summary>Forces an action; when bypassGuards is true, skips global spacing, standoff, and safety gates for debug/probes.</summary>
    public bool TryForceAction(LeviathanActionKind kind, float chartX, float chartZ, float dirX, float dirZ,
        float seaTargetX, float seaTargetZ, bool bypassGuards, out ulong beastId)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        Vector2 point = new(chartX, chartZ), direction = new(dirX, dirZ), target = new(seaTargetX, seaTargetZ);
        LeviathanKinematics.RequireFinite(point, nameof(chartX));
        LeviathanKinematics.RequireFinite(direction, nameof(dirX));
        LeviathanKinematics.RequireFinite(target, nameof(seaTargetX));
        LeviathanSettings.Require(direction != Vector2.Zero, nameof(dirX));
        beastId = 0;
        if (_world is null || !Escalation.Unlocked || _input.DeadCalm) return false;
        if (!bypassGuards && !IsSafe(point)) return false;
        bool offensive = IsOffensive(kind);
        if (!bypassGuards && offensive && !GlobalGapElapsed()) return false;

        int index = bypassGuards ? FindForcedBeastSlot() : FindAvailableBeast(offensive);
        int maxCount = bypassGuards ? LeviathanSettings.HardBeastLimit : Escalation.TargetBeastCount;
        bool add = index < 0 && ActiveCount < maxCount;
        if (index < 0 && !add) return false;
        Vector2 heading = LeviathanKinematics.UnitOr(direction, Vector2.UnitX);
        Agent candidate = add ? NewAgent(point, heading) : _agents[index];
        if (!add) Place(ref candidate, point, heading);
        if (offensive && !TryStart(ref candidate, kind, candidate.Direction, target, bypassGuards)) return false;
        candidate.IgnoreClearance = bypassGuards;
        if (kind == LeviathanActionKind.RetreatDive) BeginRetreat(ref candidate, candidate.Direction);
        if (add) AddAgent(in candidate);
        else _agents[index] = candidate;
        beastId = candidate.Id;
        return true;
    }

    private int FindForcedBeastSlot()
    {
        for (int i = 0; i < ActiveCount; i++)
            if (_agents[i].Action == LeviathanActionKind.PatrolSubmerged) return i;
        return ActiveCount < LeviathanSettings.HardBeastLimit ? -1 : 0;
    }

    public void NotifyHornPulse(float chartX, float chartZ) => NotifyHornPulse(chartX, chartZ, 1f);

    public void NotifyHornPulse(float chartX, float chartZ, float intensity)
    {
        Vector2 origin = new(chartX, chartZ);
        LeviathanKinematics.RequireFinite(origin, nameof(chartX));
        LeviathanSettings.Require(intensity is >= 0f and <= 1f, nameof(intensity));
        float range = _settings.HornRangeMeters * MathF.Sqrt(intensity);
        if (range <= 0f) return;
        for (int i = 0; i < ActiveCount; i++)
        {
            ref var beast = ref _agents[i];
            if (_clock < beast.HornResistantUntil || !CanDeter(in beast)) continue;
            if (Vector2.DistanceSquared(beast.Position, origin) > range * range || intensity <= beast.HornIntensity)
                continue;
            beast.HornIntensity = intensity;
            beast.HornOrigin = origin;
        }
    }

    public bool SampleFalseBottomDepth(float chartX, float chartZ, out float depthMeters) =>
        SampleUnderHullDepthOverride(chartX, chartZ, out depthMeters);

    public bool SampleUnderHullDepthOverride(float boatChartX, float boatChartZ, out float beastBackDepthMeters)
    {
        Vector2 point = new(boatChartX, boatChartZ);
        LeviathanKinematics.RequireFinite(point, nameof(boatChartX));
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < ActiveCount; i++)
        {
            ref readonly var beast = ref _agents[i];
            if (beast.Action != LeviathanActionKind.UnderHullStalk
                || Vector2.DistanceSquared(beast.Position, point) > Squared(LeviathanSettings.FalseBottomRadiusMeters))
                continue;
            float back = -beast.Pose.Height - beast.BodyLength * LeviathanKinematics.DorsalHeightPerBodyLength;
            if (back is >= LeviathanSettings.MinFalseBottomDepthMeters and <= LeviathanSettings.MaxFalseBottomDepthMeters)
                nearest = MathF.Min(nearest, back);
        }

        beastBackDepthMeters = float.IsFinite(nearest) ? nearest : 0f;
        return float.IsFinite(nearest);
    }

    public void ClearAll()
    {
        ActiveCount = 0;
        _turn = _attackTurn = 0;
        _nextSiteCheckAt = _clock;
    }

    public void Reset(ulong? seed = null)
    {
        _seed = seed ?? _seed;
        _randomState = _seed;
        _lastId = 0;
        _clock = _envClock = 0d;
        _lastAttackAt = _lastEruptionAt = _lastSplashdownAt = double.NegativeInfinity;
        _nextPlanCheckAt = 0d;
        _nextCallAt = FirstCallMinimumDelaySeconds + NextUnit() * FirstCallDelaySpreadSeconds;
        _observedProgression = _beaconWasLit = _inauguralPending = _inauguralPresented = false;
        _world = null;
        Escalation = default;
        ClearAll();
    }

    public void ApplySettings(in LeviathanSettings settings)
    {
        settings.Validate();
        _settings = settings;
        if (!settings.Enabled)
        {
            ClearAll();
            Escalation = default;
        }
        else if (_observedProgression)
        {
            var progression = _input.Progression;
            Escalation = LeviathanEscalationEvaluator.EvaluateValidated(in settings, in progression);
        }
    }

    private void UpdateFrame(in LeviathanStepInput input, ILeviathanWorldQuery world, in LeviathanEscalationState escalation)
    {
        if (escalation.TargetBeastCount > Escalation.TargetBeastCount) _nextSiteCheckAt = _clock;
        Escalation = escalation;
        bool lit = input.Progression.BeaconLit;
        if (!lit || !_settings.TriggerInauguralBreachOnLight) _inauguralPending = false;
        if (_observedProgression && !_beaconWasLit && lit && !_inauguralPresented
            && escalation.Unlocked && _settings.TriggerInauguralBreachOnLight)
            _inauguralPending = true;
        _observedProgression = true;
        _beaconWasLit = lit;
        _input = input;
        _world = world;
        _boat = new(input.BoatChartX, input.BoatChartZ);
        _observer = new(input.ObserverChartX, input.ObserverChartZ);
        _boatHeading = LeviathanKinematics.UnitOr(new(input.BoatHeadingX, input.BoatHeadingZ), Vector2.UnitX);
        // Weather fast-forward must preserve reaction windows and attack gaps.
        _clock += input.DeltaSeconds;
        if (escalation.Unlocked) _envClock += input.EnvDeltaSeconds;
    }

    private void AdvancePopulation(ref EventWriter events)
    {
        if (AutoScheduleEnabled) ActiveCount = Math.Min(ActiveCount, Escalation.TargetBeastCount);
        for (int i = ActiveCount - 1; i >= 0; i--)
        {
            ref var beast = ref _agents[i];
            if (OutOfRange(beast.Position) || !AdvanceAgent(ref beast, ref events))
                _agents[i] = _agents[--ActiveCount];
        }
    }

    private void Populate(ref EventWriter events)
    {
        bool premiere = _inauguralPending && !_input.DeadCalm && GlobalGapElapsed();
        if (_clock < _nextSiteCheckAt || (!premiere && ActiveCount == Escalation.TargetBeastCount)) return;
        _nextSiteCheckAt = _clock + SiteRetrySeconds;
        float bearing = MathF.Atan2(_boatHeading.Y, _boatHeading.X);
        if (premiere) TryPresentInaugural(bearing, ref events);
        int missing = Escalation.TargetBeastCount - ActiveCount;
        if (missing == 0) return;
        float spread = NextUnit() * MathF.Tau;
        for (int i = 0; i < missing; i++)
        {
            float angle = bearing + spread + i * SpawnBearingStride;
            Vector2 anchor = _input.BoatUnderway ? _boat : _observer;
            if (!TrySite(anchor, _settings.EncounterDistanceMeters, angle, -1, out var point)) continue;
            Vector2 heading = LeviathanKinematics.UnitOr(_boat - point, _boatHeading);
            var beast = NewAgent(point, heading);
            AddAgent(in beast);
        }
    }

    private void TryPresentInaugural(float bearing, ref EventWriter events)
    {
        bool add = ActiveCount < Escalation.TargetBeastCount;
        int index = add ? ActiveCount : FindAvailableBeast(offensive: true);
        if (index < 0 || !TrySite(_observer, _settings.InauguralDistanceMeters, bearing, index, out var point)) return;
        var radial = LeviathanKinematics.UnitOr(point - _observer, _boatHeading);
        var heading = LeviathanKinematics.Perpendicular(radial);
        Agent candidate = add ? NewAgent(point, heading) : _agents[index];
        if (!add) Place(ref candidate, point, heading);
        if (!TryStart(ref candidate, LeviathanActionKind.BreachSlam, heading, _observer)
            && !TryStart(ref candidate, LeviathanActionKind.BreachSlam, -heading, _observer)) return;
        candidate.Inaugural = true;
        if (add) AddAgent(in candidate);
        else _agents[index] = candidate;
        _inauguralPending = false;
        _inauguralPresented = true;
        Announce(ref _agents[index], ref events);
    }

    private bool TrySite(Vector2 anchor, FloatRange range, float bearing, int excludedIndex, out Vector2 point)
    {
        point = default;
        if (!_world!.TryPickDeepSite(anchor.X, anchor.Y, range.Min, range.Max, _settings.MinWaterDepthMeters,
            MathF.IEEERemainder(bearing, MathF.Tau), out float x, out float z)) return false;
        point = new(x, z);
        if (!float.IsFinite(x) || !float.IsFinite(z)) throw new InvalidOperationException("The deep site must be finite.");
        float distance = Vector2.Distance(point, anchor);
        if (distance < range.Min - 0.01f || distance > range.Max + 0.01f
            || Vector2.DistanceSquared(point, _boat) < Squared(_settings.EncounterDistanceMeters.Min)
            || !IsSafe(point)) return false;
        for (int i = 0; i < ActiveCount; i++)
        {
            if (i != excludedIndex && Vector2.DistanceSquared(point, _agents[i].Position) < Squared(_settings.SpawnSeparationMeters))
                return false;
        }

        return true;
    }

    private Agent NewAgent(Vector2 point, Vector2 heading)
    {
        float seed = NextUnit();
        Agent beast = new()
        {
            Id = _lastId + 1UL,
            SeedFraction = seed,
            BodyLength = _settings.BodyLengthMeters.Sample(NextUnit()),
            CooldownFraction = InitialCooldownFractionScale * NextUnit(),
            ReadySince = _clock,
            LastAttackAt = double.NegativeInfinity,
            LastEruptionAt = double.NegativeInfinity,
            LastSplashdownAt = double.NegativeInfinity,
        };
        Place(ref beast, point, heading);
        return beast;
    }

    private void AddAgent(in Agent beast)
    {
        _agents[ActiveCount++] = beast;
        _lastId = beast.Id;
    }

    private void Place(ref Agent beast, Vector2 point, Vector2 direction)
    {
        beast.Position = point;
        beast.Direction = direction;
        beast.Pose = new(-_settings.PatrolDepthMeters, 0f, 0f, 0f, 0f, 0.07f, 0f,
            beast.SeedFraction * MathF.Tau, 0.25f);
        beast.Plan = default;
        beast.LightExposure = 0f;
        beast.HornIntensity = 0f;
        beast.Age = 0f;
    }

    private void ScheduleAttack(ref EventWriter events)
    {
        if (_input.DeadCalm || ActiveCount == 0 || _clock < _nextPlanCheckAt || !GlobalGapElapsed()) return;
        _nextPlanCheckAt = _clock + PlanRetrySeconds;
        for (int offset = 0; offset < ActiveCount; offset++)
        {
            int index = (_attackTurn + offset) % ActiveCount;
            ref var beast = ref _agents[index];
            if (beast.Action != LeviathanActionKind.PatrolSubmerged || !Ready(in beast)) continue;
            float distance = Vector2.Distance(beast.Position, _boat);
            if (distance > _settings.EncounterDistanceMeters.Max) continue;
            LeviathanActionKind kind = ChooseAction(in beast, distance);
            Vector2 target = AimPoint(kind, distance);
            Vector2 facing = AttackHeading(in beast, kind, target);
            if (!TryStart(ref beast, kind, facing, target)) continue;
            _attackTurn = index + 1;
            Announce(ref beast, ref events);
            return;
        }
    }

    private LeviathanActionKind ChooseAction(in Agent beast, float distance)
    {
        if (beast.ComboBreach && distance >= _settings.EncounterDistanceMeters.Min)
            return LeviathanActionKind.BreachSlam;
        // Renormalize over attacks that can reach the boat from this patrol position.
        float breach = distance >= _settings.EncounterDistanceMeters.Min ? 0.44f : 0f;
        float tail = distance >= MinimumTailSlapDistance ? 0.18f : 0f;
        float surge = distance is >= SurgeMistRadiusMeters and <= MaxSurgeApproachMeters ? 0.16f : 0f;
        float stalk = distance <= StalkSpeedMps * StalkApproachLimitSeconds ? 0.10f : 0f;
        const float bubble = 0.12f;
        float pick = NextUnit() * (breach + tail + bubble + surge + stalk);
        if (pick < breach) return LeviathanActionKind.BreachSlam;
        if (pick < breach + tail) return LeviathanActionKind.TailSlap;
        if (pick < breach + tail + bubble) return LeviathanActionKind.BubbleNetVortex;
        return pick < breach + tail + bubble + surge ? LeviathanActionKind.SurfaceSurge : LeviathanActionKind.UnderHullStalk;
    }

    private Vector2 AimPoint(LeviathanActionKind kind, float distance)
    {
        float lead = kind switch
        {
            LeviathanActionKind.TailSlap => _settings.TailSlapWindupSeconds,
            LeviathanActionKind.SurfaceSurge => MathF.Min(distance / _settings.SurfaceSurgeSpeedMps, 4f),
            _ => 0f,
        };
        return _boat + _boatHeading * MathF.Min(_input.BoatSpeedMps * lead, MaxAttackLeadMeters);
    }

    private static Vector2 AttackHeading(in Agent beast, LeviathanActionKind kind, Vector2 target)
    {
        var toTarget = LeviathanKinematics.UnitOr(target - beast.Position, beast.Direction);
        if (kind != LeviathanActionKind.BreachSlam) return toTarget;
        return LeviathanKinematics.Perpendicular(toTarget) * Side(in beast);
    }

    private bool TryStart(ref Agent beast, LeviathanActionKind kind, Vector2 direction, Vector2 target, bool bypassGuards = false)
    {
        AttackPlan plan = PlanAttack(in beast, kind, direction, target);
        if (!bypassGuards && !CanRunPlan(in beast, in plan)) return false;
        if (plan.Duration <= 0f) return false;
        beast.Plan = plan;
        beast.Direction = direction;
        beast.ActionOrigin = beast.Position;
        beast.OriginalPose = beast.Pose;
        beast.Inaugural = beast.Announced = beast.ComboBreach = beast.SurgeMisted = beast.SurgeHit = false;
        beast.Age = 0f;
        beast.ActionStartedAt = beast.LastAttackAt = beast.ReadySince = _lastAttackAt = _clock;
        beast.LightExposure = beast.HornIntensity = 0f;
        beast.HullReachedAt = double.PositiveInfinity;
        beast.CooldownFraction = NextUnit();
        ReserveBreachTimes(ref beast, in plan);
        return true;
    }

    private AttackPlan PlanAttack(in Agent beast, LeviathanActionKind kind, Vector2 direction, Vector2 target)
    {
        return kind switch
        {
            LeviathanActionKind.BreachSlam => PlanBreach(direction, beast.SeedFraction, Side(in beast)),
            LeviathanActionKind.TailSlap => new(kind, direction, target, _settings.TailSlapWindupSeconds),
            LeviathanActionKind.BubbleNetVortex => PlanBubbleNet(in beast, direction, target),
            LeviathanActionKind.SurfaceSurge => new(kind, direction, target,
                MathF.Max(0f, Vector2.Dot(target - beast.Position, direction) + SurgeRunoutMeters) / _settings.SurfaceSurgeSpeedMps,
                Speed: _settings.SurfaceSurgeSpeedMps),
            LeviathanActionKind.UnderHullStalk => new(kind, direction, target, _settings.UnderHullStalkSeconds),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private AttackPlan PlanBubbleNet(in Agent beast, Vector2 direction, Vector2 target)
    {
        float radius = _settings.BubbleNetRadiusMeters.Sample(beast.SeedFraction);
        float approach = MathF.Abs(Vector2.Distance(beast.Position, target) - radius) / _settings.BubbleNetSpeedMps;
        return new(LeviathanActionKind.BubbleNetVortex, direction, target,
            approach + _settings.BubbleNetOrbitSeconds, approach, _settings.BubbleNetSpeedMps, radius);
    }

    private AttackPlan PlanBreach(Vector2 direction, float size, float side)
    {
        var arc = new LeviathanBreachTrajectory(_settings.BreachLaunchDepthMeters,
            _settings.BreachVerticalSpeedMps.Sample(size), _settings.BreachHorizontalSpeedMps.Sample(size),
            _settings.GravityMpsSquared, side * _settings.BreachRollDegrees.Sample(size) * LeviathanKinematics.DegreesToRadians);
        float windup = _settings.PreBreachBoilSeconds.Sample(size);
        return new(LeviathanActionKind.BreachSlam, direction, default,
            windup + arc.SplashdownSeconds + _settings.SubmergeRecoverySeconds, windup, arc.HorizontalSpeedMps, Arc: arc);
    }

    private bool CanRunPlan(in Agent beast, in AttackPlan plan)
    {
        if (plan.Duration <= 0f || !IsSafe(beast.Position)) return false;
        return plan.Kind switch
        {
            LeviathanActionKind.BreachSlam => CanBreach(in beast, in plan),
            LeviathanActionKind.TailSlap => Vector2.Distance(beast.Position, _boat) >= MinimumTailSlapDistance,
            LeviathanActionKind.BubbleNetVortex => IsSafe(plan.Target)
                && CheckBubblePath(beast.Position, in plan, Side(in beast), 0f, plan.Duration),
            LeviathanActionKind.SurfaceSurge => Vector2.Distance(beast.Position, _boat) >= SurgeMistRadiusMeters
                && CheckPath(beast.Position, beast.Position + plan.Direction * (plan.Speed * plan.Duration),
                    maxProbes: MaxSurgePathProbes),
            LeviathanActionKind.UnderHullStalk => IsSafe(plan.Target) && CheckPath(beast.Position, plan.Target),
            _ => false,
        };
    }

    private bool CanBreach(in Agent beast, in AttackPlan plan)
    {
        if (beast.Pose.Height >= -plan.Arc.LaunchDepthMeters) return false;
        float gap = Escalation.GlobalMinBreachGapSeconds;
        float floor = LeviathanSettings.MinBreachCooldownFloorSeconds;
        // Different windups and flight times can narrow the gap between effects.
        double eruption = _clock + (plan.WindupSeconds + plan.Arc.EruptionSeconds);
        double landingTime = _clock + (plan.WindupSeconds + plan.Arc.SplashdownSeconds);
        if (eruption < Math.Max(_lastEruptionAt + gap, beast.LastEruptionAt + floor)
            || landingTime < Math.Max(_lastSplashdownAt + gap, beast.LastSplashdownAt + floor))
            return false;
        Vector2 landing = beast.Position + plan.Direction * (plan.Speed * plan.Arc.SplashdownSeconds);
        float recovery = plan.Duration - plan.WindupSeconds - plan.Arc.SplashdownSeconds;
        Vector2 stop = landing + plan.Direction * LeviathanKinematics.RecoveryTravel(plan.Speed, recovery);
        float standoff = _settings.EncounterDistanceMeters.Min;
        return SegmentDistanceSquared(_boat, beast.Position, stop) >= Squared(standoff)
            && CheckPath(beast.Position, stop);
    }

    private void ReserveBreachTimes(ref Agent beast, in AttackPlan plan)
    {
        if (plan.Kind != LeviathanActionKind.BreachSlam) return;
        beast.LastEruptionAt = _lastEruptionAt = _clock + (plan.WindupSeconds + plan.Arc.EruptionSeconds);
        beast.LastSplashdownAt = _lastSplashdownAt = _clock + (plan.WindupSeconds + plan.Arc.SplashdownSeconds);
    }

    private bool Ready(in Agent beast)
    {
        float cooldown = LeviathanKinematics.Lerp(Escalation.BreachIntervalMinSeconds, Escalation.BreachIntervalMaxSeconds,
            beast.CooldownFraction);
        return _clock >= beast.ReadySince + cooldown;
    }

    private bool GlobalGapElapsed() => _clock >= _lastAttackAt + Escalation.GlobalMinBreachGapSeconds;

    private int FindAvailableBeast(bool offensive)
    {
        for (int i = 0; i < ActiveCount; i++)
        {
            ref readonly var beast = ref _agents[i];
            if (beast.Action == LeviathanActionKind.PatrolSubmerged
                && (!offensive || _clock >= beast.LastAttackAt + LeviathanSettings.MinBreachCooldownFloorSeconds))
                return i;
        }

        return -1;
    }

    private bool AdvanceAgent(ref Agent beast, ref EventWriter events)
    {
        bool safe = beast.IgnoreClearance || IsSafe(beast.Position);
        if (beast.Action == LeviathanActionKind.RetreatDive) return AdvanceRetreat(ref beast, safe);
        if (!safe || (_input.DeadCalm && IsOffensive(beast.Action)))
        {
            BeginRetreat(ref beast, LeaveBoat(in beast));
            return true;
        }

        if (beast.Action == LeviathanActionKind.PatrolSubmerged)
        {
            AdvancePatrol(ref beast);
            return true;
        }

        if (TryDeter(ref beast, ref events)) return true;
        Announce(ref beast, ref events);
        switch (beast.Action)
        {
            case LeviathanActionKind.BreachSlam: AdvanceBreach(ref beast, ref events); break;
            case LeviathanActionKind.TailSlap: AdvanceTailSlap(ref beast, ref events); break;
            case LeviathanActionKind.BubbleNetVortex: AdvanceBubbleNet(ref beast, ref events); break;
            case LeviathanActionKind.SurfaceSurge: AdvanceSurge(ref beast, ref events); break;
            case LeviathanActionKind.UnderHullStalk: AdvanceStalk(ref beast, ref events); break;
        }
        return true;
    }

    private void Announce(ref Agent beast, ref EventWriter events)
    {
        if (beast.Announced) return;
        beast.Announced = true;
        if (beast.Action == LeviathanActionKind.BreachSlam)
        {
            if (beast.Inaugural)
                events.Add(Event(in beast, LeviathanEventKind.Awakened, beast.Position, beast.ActionStartedAt));
            events.Add(Event(in beast, LeviathanEventKind.PreBreachBoil, beast.Position, beast.ActionStartedAt)
                with { RadiusMeters = 12f, SplashHeightMeters = 2.2f });
        }
        else if (beast.Action == LeviathanActionKind.TailSlap)
        {
            events.Add(Event(in beast, LeviathanEventKind.TailSlapTelegraph, beast.Position, beast.ActionStartedAt));
        }
    }

    private void AdvanceBreach(ref Agent beast, ref EventWriter events)
    {
        var plan = beast.Plan;
        var arc = plan.Arc;
        float next = Age(in beast);
        if (next < plan.WindupSeconds)
        {
            beast.Pose = LeviathanKinematics.PreBreachPose(in arc, in beast.OriginalPose, next, plan.WindupSeconds);
            beast.Age = next;
            return;
        }

        float recovery = next - (plan.WindupSeconds + arc.SplashdownSeconds);
        float arcTime = recovery < 0f ? next - plan.WindupSeconds : arc.SplashdownSeconds + recovery;
        float travel = plan.Speed * MathF.Min(arcTime, arc.SplashdownSeconds)
            + LeviathanKinematics.RecoveryTravel(plan.Speed, MathF.Max(0f, recovery));
        if (!Move(ref beast, beast.ActionOrigin + plan.Direction * travel)) return;
        EmitBreachEvents(in beast, next, ref events);
        beast.Pose = BreachPose(in beast, arcTime);
        beast.Age = next;
        if (next >= plan.Duration) EndAction(ref beast);
    }

    private void EmitBreachEvents(in Agent beast, float next, ref EventWriter events)
    {
        var plan = beast.Plan;
        float rise = plan.WindupSeconds + plan.Arc.EruptionSeconds;
        float fall = plan.WindupSeconds + plan.Arc.SplashdownSeconds;
        if (Crossed(beast.Age, next, rise))
            events.Add(Event(in beast, LeviathanEventKind.BreachErupt,
                beast.ActionOrigin + plan.Direction * (plan.Speed * plan.Arc.EruptionSeconds), beast.ActionStartedAt + rise)
                with { SplashHeightMeters = 14f, SplashIntensity = 1f });
        if (Crossed(beast.Age, next, fall))
            events.Add(Splashdown(in beast, beast.ActionStartedAt + fall));
    }

    private LeviathanEvent Splashdown(in Agent beast, double time)
    {
        var arc = beast.Plan.Arc;
        float size = beast.SeedFraction;
        var hit = arc.SampleArc(arc.SplashdownSeconds);
        Vector2 point = beast.ActionOrigin + beast.Plan.Direction * hit.TravelMeters;
        return Event(in beast, LeviathanEventKind.SplashdownImpact, point, time, 0.78f + 0.22f * size) with
        {
            WaveHeightMeters = _settings.SplashdownWaveHeightMeters.Sample(size),
            WaveSpeedMps = _settings.SplashdownWaveSpeedMps.Sample(size),
            WaveHalfThicknessMeters = _settings.SplashdownWaveHalfThicknessMeters.Sample(size),
            SplashHeightMeters = _settings.SplashdownPlumeHeightMeters.Sample(size),
            RadiusMeters = LeviathanSettings.SplashdownInitialRadiusMeters,
            ImpactEnergyJoules = LeviathanKinematics.ImpactEnergy(beast.BodyLength, hit.VerticalSpeedMps),
            SplashIntensity = 0.8f + 0.5f * size,
        };
    }

    private LeviathanPose BreachPose(in Agent beast, float arcTime)
    {
        var arc = beast.Plan.Arc;
        float launchFlukePhase = beast.OriginalPose.FlukePhase + MathF.Tau * 1.75f;
        var pose = LeviathanKinematics.AirPose(in arc, MathF.Min(arcTime, arc.SplashdownSeconds), launchFlukePhase);
        return arcTime <= arc.SplashdownSeconds ? pose : LeviathanKinematics.RecoveryPose(in pose,
            arcTime - arc.SplashdownSeconds, _settings.PatrolDepthMeters);
    }

    private void AdvanceTailSlap(ref Agent beast, ref EventWriter events)
    {
        beast.Age = Age(in beast);
        float progress = beast.Age / beast.Plan.Duration;
        float lift = LeviathanKinematics.Smooth01(progress / 0.26f);
        float slap = LeviathanKinematics.Smooth01((progress - 0.87f) / 0.13f);
        beast.Pose = beast.Pose with
        {
            Height = LeviathanKinematics.Lerp(beast.OriginalPose.Height, -4.2f, lift),
            Speed = 0f, VerticalSpeed = 0f, Pitch = -0.68f * lift + 0.67f * slap,
            SpineArch = 0.44f * lift - 0.70f * slap, FlukeAmplitude = 0.2f + 0.75f * slap,
        };
        if (beast.Age < beast.Plan.Duration) return;
        events.Add(Event(in beast, LeviathanEventKind.TailSlapImpact, beast.Position,
            beast.ActionStartedAt + beast.Plan.Duration) with
        {
            WaveHeightMeters = 3.8f + 0.9f * Escalation.Aggression01, WaveSpeedMps = 21f,
            WaveHalfThicknessMeters = 12f, SplashHeightMeters = 13f, SplashIntensity = 0.8f,
        });
        BeginRetreat(ref beast, LeaveBoat(in beast));
    }

    private void AdvanceBubbleNet(ref Agent beast, ref EventWriter events)
    {
        var plan = beast.Plan;
        float next = Age(in beast);
        float side = Side(in beast);
        if (!beast.IgnoreClearance && !CheckBubblePath(beast.ActionOrigin, in plan, side, beast.Age, next))
        {
            BeginRetreat(ref beast, LeaveBoat(in beast));
            return;
        }

        UpdateBubblePose(ref beast, next, side);
        if (Crossed(beast.Age, next, plan.WindupSeconds) || (beast.Age == 0f && plan.WindupSeconds == 0f && next > 0f))
            events.Add(Event(in beast, LeviathanEventKind.BubbleNetStart,
                BubblePoint(beast.ActionOrigin, in plan, side, plan.WindupSeconds),
                beast.ActionStartedAt + plan.WindupSeconds) with { RadiusMeters = plan.Radius });
        beast.Age = next;
        if (next < plan.Duration) return;
        if (beast.IgnoreClearance || IsSafe(plan.Target)) events.Add(Event(in beast, LeviathanEventKind.VortexFormed, plan.Target,
            beast.ActionStartedAt + plan.Duration) with { RadiusMeters = plan.Radius, SplashIntensity = 0.65f });
        beast.ComboBreach = Escalation.Escalation01 >= ComboEscalationThreshold
            && NextUnit() < _settings.BubbleNetBreachComboChance;
        if (beast.ComboBreach) beast.CooldownFraction = 0f;
        EndAction(ref beast);
    }

    private void UpdateBubblePose(ref Agent beast, float next, float side)
    {
        var plan = beast.Plan;
        var point = BubblePoint(beast.ActionOrigin, in plan, side, next);
        beast.Direction = next >= plan.WindupSeconds
            ? LeviathanKinematics.Perpendicular(LeviathanKinematics.UnitOr(point - plan.Target, -plan.Direction)) * side
            : LeviathanKinematics.UnitOr(point - beast.Position, beast.Direction);
        beast.Position = point;
        beast.Pose = LeviathanKinematics.SwimPose(in beast.Pose, -6.4f, plan.Speed, next - beast.Age, 0.27f * side);
    }

    private bool CheckBubblePath(Vector2 origin, in AttackPlan plan, float side, float from, float to)
    {
        float travel = (to - from) * plan.Speed;
        int samples = ProbeCount(travel);
        if (samples < 0) return false;
        for (int i = 1; i <= samples; i++)
        {
            float t = LeviathanKinematics.Lerp(from, to, (float)i / samples);
            if (!IsSafe(BubblePoint(origin, in plan, side, t))) return false;
        }
        return true;
    }

    private static Vector2 BubblePoint(Vector2 origin, in AttackPlan plan, float side, float time)
    {
        var radial = LeviathanKinematics.UnitOr(origin - plan.Target, -plan.Direction);
        if (time < plan.WindupSeconds)
            return Vector2.Lerp(origin, plan.Target + radial * plan.Radius, time / plan.WindupSeconds);
        float turn = (time - plan.WindupSeconds) * plan.Speed / plan.Radius;
        return plan.Target + LeviathanKinematics.Rotate(radial, side * turn) * plan.Radius;
    }

    private void AdvanceSurge(ref Agent beast, ref EventWriter events)
    {
        var plan = beast.Plan;
        float next = Age(in beast);
        Vector2 previous = beast.Position;
        if (!Move(ref beast, beast.ActionOrigin + plan.Direction * (plan.Speed * next), maxProbes: MaxSurgePathProbes)) return;
        beast.Pose = LeviathanKinematics.SwimPose(in beast.Pose, -0.9f, plan.Speed, next - beast.Age);
        EmitSurgeEvents(ref beast, previous, next, ref events);
        beast.Age = next;
        if (beast.SurgeHit || next >= plan.Duration) BeginRetreat(ref beast, LeaveBoat(in beast));
    }

    private void EmitSurgeEvents(ref Agent beast, Vector2 previous, float next, ref EventWriter events)
    {
        float distance = SegmentDistanceSquared(_boat, previous, beast.Position);
        if (distance > Squared(SurgeMistRadiusMeters) || !IsSafe(_boat)) return;
        if (!beast.SurgeMisted)
        {
            beast.SurgeMisted = true;
            events.Add(SurgeEvent(in beast, previous, next, SurgeMistRadiusMeters, LeviathanEventKind.SurgeBlowMist)
                with { SplashHeightMeters = 5f, SplashIntensity = 0.85f });
        }
        if (!beast.SurgeHit && distance <= Squared(SurgeImpactRadiusMeters))
        {
            beast.SurgeHit = true;
            events.Add(SurgeEvent(in beast, previous, next, SurgeImpactRadiusMeters, LeviathanEventKind.SurgeBoatImpact));
        }
    }

    private LeviathanEvent SurgeEvent(in Agent beast, Vector2 previous, float next, float radius, LeviathanEventKind kind)
    {
        Vector2 offset = _boat - previous;
        float forward = Vector2.Dot(offset, beast.Direction);
        float sidewaysSquared = MathF.Max(0f, offset.LengthSquared() - forward * forward);
        float entry = forward - MathF.Sqrt(MathF.Max(0f, radius * radius - sidewaysSquared));
        float time = Math.Clamp(beast.Age + entry / beast.Plan.Speed, beast.Age, next);
        return Event(in beast, kind, beast.ActionOrigin + beast.Direction * (time * beast.Plan.Speed),
            beast.ActionStartedAt + time, 0.64f + 0.36f * Escalation.Aggression01) with { RadiusMeters = radius };
    }

    private void AdvanceStalk(ref Agent beast, ref EventWriter events)
    {
        bool approaching = double.IsPositiveInfinity(beast.HullReachedAt);
        if ((!beast.IgnoreClearance && !IsSafe(_boat)) || (approaching && _clock > beast.ActionStartedAt + StalkApproachLimitSeconds))
        {
            BeginRetreat(ref beast, LeaveBoat(in beast));
            return;
        }
        float depth = _settings.StalkBackDepthMeters.Sample(beast.SeedFraction)
            + beast.BodyLength * LeviathanKinematics.DorsalHeightPerBodyLength;
        var toward = _boat - beast.Position;
        beast.Direction = LeviathanKinematics.UnitOr(toward, _boatHeading);
        float travel = MathF.Min(toward.Length(), StalkSpeedMps * MotionSeconds(StalkSpeedMps));
        if (!Move(ref beast, beast.Position + beast.Direction * travel, depth + 3f)) return;
        beast.Pose = LeviathanKinematics.SwimPose(in beast.Pose, -depth, StalkSpeedMps, MotionSeconds(StalkSpeedMps));
        if (approaching
            && Vector2.DistanceSquared(_boat, beast.Position) <= Squared(LeviathanSettings.FalseBottomRadiusMeters))
        {
            beast.HullReachedAt = _clock;
            events.Add(Event(in beast, LeviathanEventKind.DistantVocalCall, beast.Position, _clock, 0.42f));
        }
        beast.Age = (float)Math.Clamp(_clock - beast.HullReachedAt, 0d, beast.Plan.Duration);
        if (beast.Age >= beast.Plan.Duration) BeginRetreat(ref beast, LeaveBoat(in beast));
    }

    private void AdvancePatrol(ref Agent beast)
    {
        Vector2 radial = LeaveBoat(in beast);
        float radius = _settings.EncounterDistanceMeters.Min + SurgeMistRadiusMeters;
        float speed = _settings.PatrolSpeedMps;
        if (Vector2.DistanceSquared(beast.Position, _boat) > Squared(radius))
            speed *= 1f + MaxEngineApproachSpeedGain * _input.EngineNoise01;
        float dt = MotionSeconds(speed);
        Vector2 goal = _boat + radial * radius + LeviathanKinematics.Perpendicular(radial) * (20f * Side(in beast));
        Vector2 desired = LeviathanKinematics.UnitOr(goal - beast.Position, beast.Direction);
        float cross = beast.Direction.X * desired.Y - beast.Direction.Y * desired.X;
        float bearing = MathF.Atan2(cross, Vector2.Dot(beast.Direction, desired));
        float turn = Math.Clamp(bearing, -dt * PatrolTurnRadiansPerSecond, dt * PatrolTurnRadiansPerSecond);
        beast.Direction = LeviathanKinematics.Rotate(beast.Direction, turn);
        if (!Move(ref beast, beast.Position + beast.Direction * (speed * dt))) return;
        beast.Pose = LeviathanKinematics.SwimPose(in beast.Pose, -_settings.PatrolDepthMeters, speed, dt,
            Math.Clamp(turn * 3f, -0.3f, 0.3f));
    }

    private bool TryDeter(ref Agent beast, ref EventWriter events)
    {
        if (!CanDeter(in beast)) return false;
        if (beast.HornIntensity > 0f)
        {
            float intensity = beast.HornIntensity;
            beast.HornResistantUntil = _clock + _settings.HornResistanceSeconds;
            Deter(ref beast, LeviathanEventKind.DeterredByHorn, beast.HornOrigin, intensity, ref events);
            return true;
        }

        if (!CanDeterByLight(in beast)) return false;
        double start = _clock - _input.DeltaSeconds;
        double end = start + MathF.Min(_input.DeltaSeconds, DeterrableSecondsRemaining(in beast));
        float exposureWindow = (float)Math.Max(0d, end - Math.Max(start, beast.LightResistantUntil));
        float light = Irradiance(in beast);
        beast.LightExposure = light >= _settings.MinSearchlightIrradiance01 ? beast.LightExposure + exposureWindow : 0f;
        if (beast.LightExposure < _settings.SearchlightExposureSeconds) return false;
        beast.LightResistantUntil = _clock + _settings.LightResistanceSeconds;
        Vector2 source = _input.SearchlightBeam is { } beam
            ? new(beam.Origin.X, beam.Origin.Z) : new(_input.SearchlightOriginX, _input.SearchlightOriginZ);
        Deter(ref beast, LeviathanEventKind.DeterredByLight, source, light, ref events);
        return true;
    }

    private void Deter(ref Agent beast, LeviathanEventKind kind, Vector2 source, float intensity, ref EventWriter events)
    {
        Vector2 away = LeviathanKinematics.UnitOr(beast.Position - source, -beast.Direction);
        Vector2 slant = LeviathanKinematics.Rotate(away, Side(in beast) * 0.48f);
        BeginRetreat(ref beast, slant);
        events.Add(Event(in beast, kind, beast.Position, _clock, intensity));
    }

    private float Irradiance(in Agent beast)
    {
        if (!_input.SearchlightPowered) return 0f;
        if (_input.SearchlightIrradiance01 is float supplied) return supplied;
        if (_input.SearchlightBeam is { } beam)
        {
            Vector2 horizontal = beast.Position - new Vector2(beam.Origin.X, beam.Origin.Z);
            if (horizontal.LengthSquared() >= Squared(beam.RangeMeters)) return 0f;
            float surface = _world!.SampleMeanSurfaceLevel(beast.Position.X, beast.Position.Y);
            Vector3 offset = new(horizontal.X, surface + beast.Pose.Height - beam.Origin.Y, horizontal.Y);
            return ConeIrradiance(offset, beam.Forward, beam.RangeMeters, beam.HalfAngleDegrees);
        }

        return ConeIrradiance(new(beast.Position.X - _input.SearchlightOriginX, 0f, beast.Position.Y - _input.SearchlightOriginZ),
            new(_input.SearchlightDirX, 0f, _input.SearchlightDirZ), _settings.SearchlightRangeMeters, _settings.SearchlightHalfAngleDegrees);
    }

    private static float ConeIrradiance(Vector3 offset, Vector3 forward, float range, float halfAngle)
    {
        float distance = offset.Length();
        if (distance >= range) return 0f;
        float outerCos = MathF.Cos(halfAngle * LeviathanKinematics.DegreesToRadians);
        float cos = distance > 0f ? Vector3.Dot(Vector3.Normalize(forward), offset / distance) : 1f;
        return LeviathanKinematics.Smooth01((cos - outerCos) / (1f - outerCos))
            * (1f - LeviathanKinematics.Smooth01((distance / range - 0.55f) / 0.45f));
    }

    private static bool CanDeter(in Agent beast) => IsOffensive(beast.Action)
        && (beast.Action != LeviathanActionKind.BreachSlam || beast.Age < beast.Plan.WindupSeconds);

    private static bool CanDeterByLight(in Agent beast) =>
        beast.Action is LeviathanActionKind.BreachSlam or LeviathanActionKind.SurfaceSurge;

    private static float DeterrableSecondsRemaining(in Agent beast) =>
        (beast.Action == LeviathanActionKind.BreachSlam ? beast.Plan.WindupSeconds : beast.Plan.Duration) - beast.Age;

    private void BeginRetreat(ref Agent beast, Vector2 direction)
    {
        beast.Plan = new(LeviathanActionKind.RetreatDive, direction, default, _settings.SubmergeRecoverySeconds);
        beast.Direction = direction;
        beast.ActionStartedAt = _clock;
        beast.Age = 0f;
        beast.LightExposure = beast.HornIntensity = 0f;
        beast.Inaugural = beast.IgnoreClearance = beast.ComboBreach = false;
    }

    private bool AdvanceRetreat(ref Agent beast, bool safe)
    {
        float next = Age(in beast);
        float dt = next - beast.Age;
        float speed = _settings.PatrolSpeedMps;
        if (dt > 0f && !TryRetreatCourse(ref beast, speed * dt)) speed = 0f;
        float targetDepth = safe ? _settings.PatrolDepthMeters : Math.Clamp(Depth(beast.Position) - 3f, 0f, _settings.PatrolDepthMeters);
        beast.Pose = LeviathanKinematics.SwimPose(in beast.Pose, -targetDepth, speed, dt);
        beast.Age = next;
        if (next < beast.Plan.Duration) return true;
        if (!IsSafe(beast.Position)) return false;
        EndAction(ref beast);
        return true;
    }

    private bool TryRetreatCourse(ref Agent beast, float travel)
    {
        Vector2 heading = beast.Direction;
        Vector2 across = LeviathanKinematics.Perpendicular(heading) * Side(in beast);
        if (TryRetreatMove(ref beast, heading, travel)) return true;
        if (TryRetreatMove(ref beast, across, travel)) return true;
        if (TryRetreatMove(ref beast, -across, travel)) return true;
        return TryRetreatMove(ref beast, -heading, travel);
    }

    private bool TryRetreatMove(ref Agent beast, Vector2 heading, float travel)
    {
        Vector2 point = beast.Position + heading * travel;
        if (!CheckPath(beast.Position, point)) return false;
        beast.Position = point;
        beast.Direction = heading;
        return true;
    }

    private static void EndAction(ref Agent beast)
    {
        beast.Plan = default;
        beast.Age = 0f;
        beast.Inaugural = beast.IgnoreClearance = false;
        beast.LightExposure = beast.HornIntensity = 0f;
    }

    private void ScheduleVocalCall(ref EventWriter events)
    {
        if (_input.DeadCalm || ActiveCount == 0 || _envClock < _nextCallAt) return;
        int index = _turn % ActiveCount;
        ref readonly var beast = ref _agents[index];
        float intensity = BaseVocalCallIntensity + VocalCallAggressionGain * Escalation.Aggression01;
        events.Add(Event(in beast, LeviathanEventKind.DistantVocalCall, beast.Position, _clock, intensity));
        _turn = index + 1;
        _nextCallAt = _envClock + _settings.DistantCallIntervalSeconds.Sample(NextUnit());
    }

    private LeviathanAgentView AgentView(in Agent beast)
    {
        var pose = beast.Pose;
        var phase = BreachPhase(in beast);
        float progress = beast.Action == LeviathanActionKind.PatrolSubmerged ? 0f : beast.Age / beast.Plan.Duration;
        return new(beast.Id, beast.Position.X, beast.Position.Y, pose.Height, beast.Direction.X, beast.Direction.Y,
            pose.Pitch, pose.Roll, pose.SpineArch, pose.LateralBend, pose.FlukePhase, pose.FlukeAmplitude,
            beast.Direction.X * pose.Speed, pose.VerticalSpeed, beast.Direction.Y * pose.Speed,
            pose.Height < 0f, pose.Height > 0f, beast.Action, phase, progress, beast.BodyLength, pose.Height >= -VisibleDepthMeters);
    }

    private static LeviathanBreachPhase BreachPhase(in Agent beast)
    {
        if (beast.Action != LeviathanActionKind.BreachSlam) return LeviathanBreachPhase.None;
        if (beast.Age < beast.Plan.WindupSeconds) return LeviathanBreachPhase.PreBreachBoil;
        float recovery = beast.Age - (beast.Plan.WindupSeconds + beast.Plan.Arc.SplashdownSeconds);
        if (recovery < 0f) return LeviathanBreachPhase.AirborneArc;
        return recovery < SplashdownPhaseSeconds
            ? LeviathanBreachPhase.Splashdown : LeviathanBreachPhase.SubmergeRecovery;
    }

    private bool Move(ref Agent beast, Vector2 point, float depth = 0f, int maxProbes = MaxPathProbes)
    {
        if (beast.IgnoreClearance || CheckPath(beast.Position, point, depth, maxProbes))
        {
            beast.Position = point;
            return true;
        }

        BeginRetreat(ref beast, LeaveBoat(in beast));
        return false;
    }

    private bool CheckPath(Vector2 from, Vector2 to, float depth = 0f, int maxProbes = MaxPathProbes)
    {
        int samples = ProbeCount(Vector2.Distance(from, to), maxProbes);
        if (samples < 0) return false;
        for (int i = 1; i <= samples; i++)
            if (!IsSafe(Vector2.Lerp(from, to, (float)i / samples), depth)) return false;
        return true;
    }

    private static int ProbeCount(float travel, int maxProbes = MaxPathProbes) => travel <= PathProbeSpacingMeters * maxProbes
        ? Math.Max(1, (int)MathF.Ceiling(travel / PathProbeSpacingMeters)) : -1;

    private bool IsSafe(Vector2 point, float depth = 0f)
    {
        float minimum = MathF.Max(depth, _settings.MinWaterDepthMeters);
        return _world!.IsWaterSafe(point.X, point.Y, minimum) && Depth(point) >= minimum;
    }

    private float Depth(Vector2 point)
    {
        float depth = _world!.SampleWaterDepth(point.X, point.Y);
        if (!float.IsFinite(depth)) throw new InvalidOperationException("Chart water depth must be finite.");
        return depth;
    }

    private float Age(in Agent beast) => (float)Math.Min(_clock - beast.ActionStartedAt, beast.Plan.Duration);

    private float MotionSeconds(float speed) => MathF.Min(_input.DeltaSeconds, (MaxPathProbes - 1) * PathProbeSpacingMeters / speed);

    private bool OutOfRange(Vector2 point) => Vector2.DistanceSquared(point, _observer) > Squared(_settings.DespawnDistanceMeters)
        && Vector2.DistanceSquared(point, _boat) > Squared(_settings.DespawnDistanceMeters);

    private Vector2 LeaveBoat(in Agent beast) => LeviathanKinematics.UnitOr(beast.Position - _boat, -_boatHeading);

    private static float Side(in Agent beast) => (beast.Id & 1UL) == 0UL ? 1f : -1f;

    private static bool IsOffensive(LeviathanActionKind kind) =>
        kind is not (LeviathanActionKind.PatrolSubmerged or LeviathanActionKind.RetreatDive);

    private static bool Crossed(float oldAge, float newAge, float boundary) => oldAge < boundary && newAge >= boundary;

    private static float Squared(float value) => value * value;

    private static float SegmentDistanceSquared(Vector2 point, Vector2 from, Vector2 to)
    {
        Vector2 span = to - from;
        float lengthSquared = span.LengthSquared();
        if (lengthSquared <= 0f) return Vector2.DistanceSquared(point, from);
        float fraction = Math.Clamp(Vector2.Dot(point - from, span) / lengthSquared, 0f, 1f);
        return Vector2.DistanceSquared(point, from + span * fraction);
    }

    private float NextUnit()
    {
        unchecked
        {
            ulong bits = _randomState += 0x9E3779B97F4A7C15UL;
            bits = (bits ^ (bits >> 30)) * 0xBF58476D1CE4E5B9UL;
            bits = (bits ^ (bits >> 27)) * 0x94D049BB133111EBUL;
            return ((bits ^ (bits >> 31)) >> 40) * (1f / (1 << 24));
        }
    }

    private static LeviathanEvent Event(in Agent beast, LeviathanEventKind kind, Vector2 point, double time, float intensity = 1f)
        => new(beast.Id, kind, point.X, point.Y, beast.Direction.X, beast.Direction.Y, intensity, 0f, 0f, 0f, 0f,
            beast.SeedFraction, IsInaugural: beast.Inaugural, SimulationTimeSeconds: time);

    private readonly record struct AttackPlan(LeviathanActionKind Kind, Vector2 Direction, Vector2 Target, float Duration,
        float WindupSeconds = 0f, float Speed = 0f, float Radius = 0f, LeviathanBreachTrajectory Arc = default);

    private struct Agent
    {
        public ulong Id;
        public Vector2 Position;
        public Vector2 Direction;
        public LeviathanPose Pose;
        public float BodyLength;
        public float SeedFraction;
        public AttackPlan Plan;
        public Vector2 ActionOrigin;
        public LeviathanPose OriginalPose;
        public float Age;
        public double ActionStartedAt;
        public double ReadySince;
        public double LastAttackAt;
        public double LastEruptionAt;
        public double LastSplashdownAt;
        public float CooldownFraction;
        public bool Inaugural;
        public bool IgnoreClearance;
        public bool Announced;
        public bool ComboBreach;
        public bool SurgeMisted;
        public bool SurgeHit;
        public double HullReachedAt;
        public float LightExposure;
        public double LightResistantUntil;
        public float HornIntensity;
        public Vector2 HornOrigin;
        public double HornResistantUntil;
        public readonly LeviathanActionKind Action => Plan.Kind;
    }

    private ref struct EventWriter
    {
        private readonly Span<LeviathanEvent> _buffer;
        public int Count { get; private set; }
        public EventWriter(Span<LeviathanEvent> buffer) => _buffer = buffer;
        public void Add(in LeviathanEvent item) => _buffer[Count++] = item;
    }
}
