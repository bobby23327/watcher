using Godot;
using Watcher.Domain.Bridges;
using System;
using System.Collections.Generic;
using System.IO;

[Tool]
[GlobalClass]
public partial class CoastalRopeBridge : Node3D, IEnvironmentPlayback, IWindReceiver
{
    public float EnvironmentRate { private get; set; } = 1;
    public const float MinSpan = 2.0f;
    private const int DeckPhysicsPriority = -10;
    private const float LandingImpactThreshold = 0.8f;
    private const float MaxLandingImpactSpeed = 6.5f;
    private const float LandingMomentumTransfer = 0.58f;
    private const float WalkingFootfallSpeed = 0.18f;
    private const float BriskFootfallSpeed = 0.82f;
    [ExportGroup("Surveyed landings")]
    private Vector3 _mainAnchor = new Vector3(-20, 15, 12);
    [Export]
    public Vector3 MainAnchor
    {
        get => _mainAnchor;
        set
        {
            _mainAnchor = value;
            QueueRebuild();
        }
    }
    private Vector3 _outerAnchor = new Vector3(-36, 15, 29);
    [Export]
    public Vector3 OuterAnchor
    {
        get => _outerAnchor;
        set
        {
            _outerAnchor = value;
            QueueRebuild();
        }
    }
    [ExportGroup("Suspension deck")]
    private float _clearWidth = 1.36f;
    [Export]
    public float ClearWidth
    {
        get => _clearWidth;
        set
        {
            _clearWidth = value;
            QueueRebuild();
        }
    }
    private float _cableSag = 2.15f;
    [Export]
    public float CableSag
    {
        get => _cableSag;
        set
        {
            _cableSag = value;
            QueueRebuild();
        }
    }
    private int _articulatedBays = 19;
    [Export]
    public int ArticulatedBays
    {
        get => _articulatedBays;
        set
        {
            _articulatedBays = value;
            QueueRebuild();
        }
    }
    private BridgeConditionProfile _condition;
    [Export]
    public BridgeConditionProfile Condition
    {
        get => _condition;
        set
        {
            if (_condition == value) return;
            if (IsInsideTree() && _condition != null) _condition.Changed -= OnConditionChanged;
            _condition = value;
            if (IsInsideTree() && _condition != null) _condition.Changed += OnConditionChanged;
            OnConditionChanged();
        }
    }
    private bool _batchDeckVisuals;
    [Export]
    public bool BatchDeckVisuals
    {
        get => _batchDeckVisuals;
        set
        {
            _batchDeckVisuals = value;
            QueueRebuild();
        }
    }

    [Export] public BridgeBakedDeck BakedDeck { get; set; }

    public float RiderLoad => _motion.RiderLoad;
    internal float WindSwaySpeed => _air.SwaySpeed;
    private readonly BridgeMotion _motion = new();
    private readonly HashSet<CharacterBody3D> _riders = new();
    private readonly HashSet<ulong> _landedActors = new();
    private HorizontalWind _wind = HorizontalWind.SeaBreeze;
    private BridgeRopes _rig;
    private BridgeDeckVisuals _deckVisuals;
    private BridgeAerodynamics _air;
    private Node3D _assembly;
    private BridgeDeckBay[] _bays = [];
    private Vector3[] _centers = [];
    private Vector3[] _banks = [];
    private Vector3[] _rest = [];
    private float[] _rolls = [];
    private bool _rebuildPending = false;
    private bool _streamingAssembly;
    private bool _conditionChangedDuringAssembly;
    private bool SingleSuspendedBay => _bays.Length == BridgeMotion.MinimumBays;

    public override void _EnterTree()
    {
        if (_condition != null) _condition.Changed += OnConditionChanged;
    }

    public override void _Ready()
    {
        ProcessPhysicsPriority = DeckPhysicsPriority;
        if (_streamingAssembly)
        {
            SetProcess(false);
            SetPhysicsProcess(false);
        }
        else Rebuild();
    }

    public override void _ExitTree()
    {
        if (_condition != null) _condition.Changed -= OnConditionChanged;
        _rebuildPending = false;
        RequestReady();
    }

    public Error SetWeather(WatchStation.SeaState state)
    {
        if (!Enum.IsDefined(state)) return Error.InvalidParameter;
        SetWind(state.DefaultWind());
        return Error.Ok;
    }

    public void SetWind(HorizontalWind wind) => _wind = wind;

    public Vector3 SampleDeckPosition(float progress)
    {
        if (!(progress >= 0f && progress <= 1f)) throw new ArgumentOutOfRangeException(nameof(progress));
        if (_bays.Length == 0 || _streamingAssembly)
            throw new InvalidOperationException("The bridge deck has not been built.");
        float position = progress * _bays.Length;
        int bay = BayIndex(progress);
        var centers = BayCenters(bay);
        return ToGlobal(centers[bay].Lerp(centers[bay + 1], position - bay));
    }

    internal (Vector3 Position, float Speed) SampleStrain()
    {
        var (progress, speed) = _motion.PeakStrain(ClearWidth * 0.5f);
        return (SampleDeckPosition(progress), speed);
    }

    private void QueueRebuild()
    {
        if (IsNodeReady() && !_rebuildPending && !_streamingAssembly)
        {
            _rebuildPending = true;
            Callable.From(RebuildIfPending).CallDeferred();
        }
    }

    private void OnConditionChanged()
    {
        if (_streamingAssembly) _conditionChangedDuringAssembly = true;
        else QueueRebuild();
    }

    private void RebuildIfPending()
    {
        if (_rebuildPending && IsInsideTree()) Rebuild();
    }

    private void Rebuild()
    {
        _rebuildPending = false;
        var condition = CompileCondition();
        ConfigureMotion();
        StartAssembly(RestPoints());
        BuildComponents(condition);
        Pose(0);
        FinishAssembly();
    }

    internal IEnumerable<Action> BeginStreamedAssembly()
    {
        if (IsInsideTree() || _assembly != null || _streamingAssembly)
            throw new InvalidOperationException("Streamed bridge assembly requires a newly instantiated, detached bridge.");
        if (!BatchDeckVisuals || BakedDeck == null)
            throw new InvalidDataException($"Streamed bridge {SceneFilePath} must reference baked deck batches.");
        ConfigureMotion();
        var rest = RestPoints();
        var condition = CompileCondition();
        BakedDeck.ValidateLayout(rest, this, condition);
        _streamingAssembly = true;
        return StreamComponents(BakedDeck, rest, condition);
    }

    internal BridgeBakedDeck BakeDeck()
    {
        if (IsInsideTree()) throw new InvalidOperationException("Bake the bridge from its detached scene.");
        ConfigureMotion();
        return BridgeBakedDeck.Bake(this, RestPoints(), _motion, CompileCondition());
    }

    private void ConfigureMotion() => _motion.Configure(MainAnchor, OuterAnchor, CableSag, ClearWidth, ArticulatedBays);

    private BridgeCondition CompileCondition() => Condition?.Compile(ArticulatedBays, BridgeJoinery.PlanksPerBay)
        ?? BridgeCondition.Compile(ArticulatedBays, BridgeJoinery.PlanksPerBay, [], []);

    private Vector3[] RestPoints()
    {
        var rest = new Vector3[ArticulatedBays + 1];
        for (int i = 0; i < rest.Length; i++) rest[i] = _motion.RestingPoint((float)i / ArticulatedBays);
        return rest;
    }

    private void StartAssembly(Vector3[] rest)
    {
        _riders.Clear();
        if (GodotObject.IsInstanceValid(_assembly))
        {
            RemoveChild(_assembly);
            _assembly.QueueFree();
        }
        _assembly = new Node3D();
        _assembly.Name = "SuspensionAssembly";
        AddChild(_assembly);
        _rest = rest;
        _bays = new BridgeDeckBay[ArticulatedBays];
        _centers = new Vector3[rest.Length];
        _banks = new Vector3[rest.Length];
        _rolls = new float[rest.Length];
        _air = new BridgeAerodynamics(ArticulatedBays);
        _deckVisuals = BatchDeckVisuals ? new BridgeDeckVisuals(_rest, _motion.Across) : null;
    }

    private void BuildComponents(BridgeCondition condition)
    {
        var joinery = new BridgeJoinery();
        for (int i = 0; i < ArticulatedBays; i++)
        {
            bool suspended = i > 0 && i < ArticulatedBays - 1;
            var bay = joinery.BuildBay(this, i, _rest[i].DistanceTo(_rest[i + 1]), ClearWidth, suspended, condition, _deckVisuals);
            _bays[i] = bay;
            _assembly.AddChild(bay);
        }
        _deckVisuals?.Build(_assembly, joinery, ClearWidth);
        var shoreCords = new List<BridgeRigVisuals.ShoreCord>();
        AddLanding(joinery, MainAnchor, _motion.Horizontal, "MainMooring", shoreCords);
        AddLanding(joinery, OuterAnchor, -_motion.Horizontal, "OuterMooring", shoreCords);
        PrepareRig(condition);
        for (int bay = 0; bay < _bays.Length; bay++) _rig.BuildGuards(bay, _rest);
        foreach (var step in _rig.BuildVisuals(joinery.MakeHitch(), shoreCords)) step();
    }

    private IEnumerable<Action> StreamComponents(BridgeBakedDeck deck, Vector3[] rest, BridgeCondition condition)
    {
        yield return () => StartStreamedMount(rest, condition);
        for (int section = 0; section < deck.SectionCount; section++)
        {
            int index = section;
            yield return () => MountBakedBays(deck, index);
            yield return () => MountBakedSection(deck, index);
        }
        yield return () => _assembly.AddChild(deck.InstantiateMainMooring());
        yield return () => _assembly.AddChild(deck.InstantiateOuterMooring());
        foreach (var step in _rig.BuildVisuals(deck.Hitch, deck.ReadShoreCords())) yield return step;
        yield return CompleteStreamedMount;
    }

    private void StartStreamedMount(Vector3[] rest, BridgeCondition condition)
    {
        StartAssembly(rest);
        UpdateDeckPath();
        PrepareRig(condition);
    }

    private void PrepareRig(BridgeCondition condition)
    {
        _rig = new BridgeRopes { Name = "HandropesAndHangers" };
        _rig.Prepare(_bays, _rest, _motion.Across, ClearWidth, condition);
        _assembly.AddChild(_rig);
    }

    private void MountBakedBays(BridgeBakedDeck deck, int section)
    {
        int first = section * BridgeDeckVisuals.BaysPerSection;
        int end = Math.Min(first + BridgeDeckVisuals.BaysPerSection, _bays.Length);
        for (int i = first; i < end; i++)
        {
            var bay = deck.InstantiateBay(this, i);
            _bays[i] = bay;
            bay.Transform = BayPose(i);
            _rig.BuildGuards(i, _rest);
            _rig.RefitBay(i, _centers, _banks, 0f, 0f, _wind, _air);
            _assembly.AddChild(bay);
        }
    }

    private void MountBakedSection(BridgeBakedDeck deck, int index)
    {
        var (mesh, bounds) = deck.ReadSection(index);
        _deckVisuals.AttachSection(_assembly, index, mesh, bounds, ClearWidth);
    }

    private void CompleteStreamedMount()
    {
        _deckVisuals.Capture(_bays, reset: true);
        _rig.CapturePose(_centers, _rolls, _air);
        _rig.Present();
        FinishAssembly();
    }

    private void FinishAssembly()
    {
        GetNode<Marker3D>("MainLanding").Position = MainAnchor;
        GetNode<Marker3D>("OuterLanding").Position = OuterAnchor;
        _streamingAssembly = false;
        SetPhysicsProcess(!Engine.IsEditorHint());
        SetProcess(!Engine.IsEditorHint());
        if (_conditionChangedDuringAssembly)
        {
            _conditionChangedDuringAssembly = false;
            QueueRebuild();
        }
    }

    private void AddLanding(BridgeJoinery joinery, Vector3 at, Vector3 travel, string id,
        List<BridgeRigVisuals.ShoreCord> shoreCords)
    {
        var bearingLength = _motion.HorizontalLength / ArticulatedBays;
        Node3D landing = joinery.BuildLanding(at, travel, _motion.Across, ClearWidth, bearingLength, shoreCords);
        landing.Name = id;
        _assembly.AddChild(landing);
    }

    public override void _PhysicsProcess(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        if (Engine.IsEditorHint() || _bays.Length == 0)
            return;
        GatherLoads();
        _landedActors.Clear();
        _air.Advance(delta * EnvironmentRate, _wind, GlobalTransform, _motion.Across, _rest);
        _motion.Tick(delta);
        Pose(delta);
    }

    public override void _Process(double delta)
    {
        _rig.Present();
        // Skin poses follow the same fractional physics step as the bridge's node transforms.
        if (_deckVisuals != null && IsVisibleInTree())
            _deckVisuals.Present(IsPhysicsInterpolatedAndEnabled() ? (float)Engine.GetPhysicsInterpolationFraction() : 1f);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResetPhysicsInterpolation && IsNodeReady() && !_streamingAssembly)
            _deckVisuals?.Capture(_bays, reset: true);
    }

    internal void AddRider(CharacterBody3D actor) => _riders.Add(actor);
    internal void RemoveRider(CharacterBody3D actor) => _riders.Remove(actor);

    private void GatherLoads()
    {
        _motion.BeginLoads();
        foreach (var bay in _bays) bay.ClearBoardLoads();
        foreach (var body in _riders)
        {
            if (!TryTread(body.GlobalPosition, out var progress, out var feet)) continue;
            _motion.AddRider(progress, AcrossOffset(feet), body.GetGravity().Length());
            _bays[BayIndex(progress)].LoadBoard(feet.Z);
        }
    }

    internal void LandOnDeck(PlayerContact contact)
    {
        var actor = contact.Actor;
        if (actor is not IWeightBearingActor { BearsWeight: true })
            return;
        float impactSpeed = -contact.RelativeVelocity.Dot(actor.UpDirection);
        if (impactSpeed >= LandingImpactThreshold && _landedActors.Add(actor.GetInstanceId()))
            LoadImpulse(contact.Position, Mathf.Min(impactSpeed, MaxLandingImpactSpeed) * LandingMomentumTransfer);
    }

    internal void PlantFoot(Vector3 position, float pace) =>
        LoadImpulse(position, Mathf.Lerp(WalkingFootfallSpeed, BriskFootfallSpeed, pace));

    private void LoadImpulse(Vector3 position, float equivalentSpeed)
    {
        if (!TryTread(position, out var progress, out var feet)) return;
        _motion.AddImpulse(progress, AcrossOffset(feet), equivalentSpeed);
        _bays[BayIndex(progress)].KickBoard(feet.Z, equivalentSpeed);
    }

    private bool TryTread(Vector3 worldPoint, out float progress, out Vector3 bayPoint)
    {
        var local = ToLocal(worldPoint);
        progress = _motion.LongitudinalProgress(local);
        if (progress < 0f || progress > 1f)
        {
            bayPoint = default;
            return false;
        }
        var bay = _bays[BayIndex(progress)];
        bayPoint = bay.Transform.AffineInverse() * local;
        return bay.ReachesTread(bayPoint);
    }

    private int BayIndex(float progress) => Mathf.Min(Mathf.FloorToInt(progress * _bays.Length), _bays.Length - 1);

    private float AcrossOffset(Vector3 feet) => Mathf.Clamp(feet.X, -ClearWidth * 0.5f, ClearWidth * 0.5f);

    private void Pose(float delta)
    {
        UpdateDeckPath();
        for (int i = 0; i < _bays.Length; i++)
        {
            if (delta > 0f && (i == 0 || i == _bays.Length - 1)) continue;
            _bays[i].Transform = BayPose(i);
            _bays[i].AnimateBoards(delta);
        }
        _deckVisuals?.Capture(_bays, reset: delta == 0f);
        _rig.Refit(_centers, _banks, _rolls, delta, delta * EnvironmentRate, _wind, _air);
        if (delta == 0f) _rig.Present();
    }

    private void UpdateDeckPath()
    {
        for (int i = 0; i < _centers.Length; i++)
        {
            // Both ends of the only suspended bay follow its movable midpoint between fixed landings.
            bool followsMidpoint = SingleSuspendedBay && i is 1 or 2;
            float u = followsMidpoint ? 0.5f : (float)i / _bays.Length;
            var wind = followsMidpoint ? _air.MidpointPose : _air.Pose(i);
            _centers[i] = _rest[i] + _motion.Across * wind.Sway + Vector3.Up * (_motion.HeightOffset(u) + wind.Heave);
            _rolls[i] = _motion.BankAngle(u, wind.Roll);
            _banks[i] = _motion.Across.Rotated(_motion.Horizontal, _rolls[i]);
        }
    }

    private Vector3[] BayCenters(int index) => SingleSuspendedBay && index != 1 ? _rest : _centers;

    private Transform3D BayPose(int index)
    {
        var centers = BayCenters(index);
        var a = centers[index];
        var b = centers[index + 1];
        var along = a.DirectionTo(b);
        var across = centers == _rest ? _motion.Across : _banks[index] + _banks[index + 1];
        var up = along.Cross(across).Normalized();
        return new Transform3D(new Basis(up.Cross(along), up, along), (a + b) * 0.5f);
    }
}
