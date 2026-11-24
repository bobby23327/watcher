using Godot;
using System;

[Tool]
[GlobalClass]
public partial class CoastalRopeBridge : Node3D, IEnvironmentPlayback, IWindReceiver
{
    public float EnvironmentRate { private get; set; } = 1;
    public const float MinSpan = 2.0f;
    public const string RiderGroup = "rope_bridge_rider";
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
    public float RiderLoad
    {
        get => _motion.RiderLoad;
    }
    private BridgeMotion _motion = new BridgeMotion();
    private HorizontalWind _wind = HorizontalWind.SeaBreeze;
    private BridgeRopes _rig;
    private Node3D _assembly;
    private Godot.Collections.Array<AnimatableBody3D> _bays = new();
    private Vector3[] _centers = [];
    private Vector3[] _banks = [];
    private bool _rebuildPending = false;

    public override void _Ready()
    {
        ProcessPhysicsPriority = -10;
        Rebuild();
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
        if (!(progress >= 0.0f && progress <= 1.0f))
            throw new InvalidOperationException("Deck progress must be between its two fixed landings.");
        return ToGlobal(_motion.Point(progress));
    }

    private void QueueRebuild()
    {
        if (IsNodeReady() && !_rebuildPending)
        {
            _rebuildPending = true;
            Callable.From(Rebuild).CallDeferred();
        }
    }

    private void Rebuild()
    {
        _rebuildPending = false;
        var run = new Vector2(OuterAnchor.X - MainAnchor.X, OuterAnchor.Z - MainAnchor.Z).Length();
        if (run <= MinSpan || ClearWidth <= 0.0f || CableSag <= 0.0f || ArticulatedBays < 3)
        {
            GD.PushError("Rope bridge needs distinct landings, positive width and sag, and at least three bays.");
            return;
        }
        _motion.Configure(MainAnchor, OuterAnchor, CableSag, ClearWidth, ArticulatedBays);
        if (GodotObject.IsInstanceValid(_assembly))
        {
            RemoveChild(_assembly);
            _assembly.QueueFree();
        }
        _assembly = new Node3D();
        _assembly.Name = "SuspensionAssembly";
        AddChild(_assembly);
        BuildComponents();
        Pose(0);
        GetNode<Marker3D>("MainLanding").Position = MainAnchor;
        GetNode<Marker3D>("OuterLanding").Position = OuterAnchor;
    }

    private void BuildComponents()
    {
        var joinery = new BridgeJoinery();
        _bays.Clear();
        _centers = new Vector3[ArticulatedBays + 1];
        _banks = new Vector3[ArticulatedBays + 1];
        for (int i = 0; i < ArticulatedBays; i++)
        {
            var a = _motion.RestingPoint((float)i / ArticulatedBays);
            var b = _motion.RestingPoint((float)(i + 1) / ArticulatedBays);
            var bay = joinery.BuildBay(i, a.DistanceTo(b), ClearWidth);
            _bays.Add(bay);
            _assembly.AddChild(bay);
        }
        AddLanding(joinery, MainAnchor, _motion.Horizontal, "MainMooring");
        AddLanding(joinery, OuterAnchor, -_motion.Horizontal, "OuterMooring");
        _rig = new BridgeRopes();
        _rig.Name = "HandropesAndHangers";
        _rig.Prepare(_bays, joinery.MakeHitch(), joinery.Fittings);
        _assembly.AddChild(_rig);
    }

    private void AddLanding(BridgeJoinery joinery, Vector3 at, Vector3 travel, string id)
    {
        var bearingLength = _motion.HorizontalLength / ArticulatedBays;
        Node3D landing = joinery.BuildLanding(at, travel, _motion.Across, ClearWidth, bearingLength);
        landing.Name = id;
        _assembly.AddChild(landing);
    }

    public override void _PhysicsProcess(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        if (Engine.IsEditorHint() || _bays.Count == 0)
            return;
        var side = (GlobalBasis * _motion.Across).Normalized();
        float crosswind = new Vector2(side.X, side.Z).Dot(_wind.Heading) * _wind.SwayStrength();
        var centre = ToGlobal(_motion.RestingPoint(0.5f));
        float gust = _wind.GustAt(centre, _motion.Clock);
        _motion.Tick(delta * EnvironmentRate, crosswind * Mathf.Lerp(0.26f, 1f, gust), LoadProgress(), delta);
        Pose(delta);
    }

    private float LoadProgress()
    {
        foreach (var actor in GetTree().GetNodesInGroup(RiderGroup))
        {
            if (actor is CharacterBody3D body && body.IsOnFloor())
            {
                var progress = _motion.RiderProgress(ToLocal(body.GlobalPosition));
                if (progress >= 0.0f)
                    return progress;
            }
        }
        return -1.0f;
    }

    private void Pose(float delta)
    {
        for (int i = 0; i < _centers.Length; i++)
        {
            var u = (float)i / ArticulatedBays;
            _centers[i] = _motion.Point(u);
            _banks[i] = _motion.Bank(u);
        }
        for (int i = 0; i < _bays.Count; i++)
        {
            var along = (_centers[i + 1] - _centers[i]).Normalized();
            var approxSide = (_banks[i + 1] + _banks[i]).Normalized();
            var up = along.Cross(approxSide).Normalized();
            var frame = new Basis(up.Cross(along), up, along);
            _bays[i].Transform = new Transform3D(frame, (_centers[i + 1] + _centers[i]) * 0.5f);
        }
        _rig.Refit(_centers, _banks, ClearWidth, delta, _wind, _motion.Clock, delta * EnvironmentRate);
    }
}
