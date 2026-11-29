using Godot;
using System;
using Kind = PatrolInteractionKind;

public partial class PatrolStormInteraction : Node
{
    private const string PorchDoorId = "lighthouse_porch_door";
    private const float RaiseSeconds = 0.22f;
    private const float ImpactReach = 7f;
    private const float GripHintOpeningLimit = 0.985f;
    private PatrolPlayer _player;
    private WatchStation _station;
    private PorchPressureDoor _door;
    private CapsuleShape3D _capsule;
    private CoastalSubmersion _submersion;
    private BinocularReticle _reticle;
    private Node3D _glasses;
    private MeshInstance3D[] _glassParts;
    private readonly Godot.Collections.Array<Rid> _playerExclusion = new();
    private Kind _held;
    private float _restFov;
    private float _previousObservation;
    internal float ObservationAmount { get; private set; }
    internal bool PushingDoor => _held == Kind.PushDoor;
    internal Vector3 DoorGripPosition => _door.GripPosition;
    internal event Action<float> DoorSlam;
    internal event Action<Node3D> DoorLeaving;
    internal bool CanUseOnFoot => IsInstanceValid(_player) && !_player.Piloting
        && _player.CurrentMedium == SurveyWalker.Medium.Land && !_submersion.IsSubmerged;
    private bool DoorInWorld => IsInstanceValid(_door) && _door.IsInsideTree() && !_door.IsQueuedForDeletion()
        && ScopedSceneNodes.Contains(_station, _door);

    internal void Bind(PatrolPlayer player, WatchStation station)
    {
        if (_player != null) throw new InvalidOperationException("Storm interaction is already bound.");
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(station);
        _capsule = player.GetNodeOrNull<CollisionShape3D>("Shape")?.Shape as CapsuleShape3D
            ?? throw new InvalidOperationException("The porch door needs the patrol capsule dimensions.");
        _submersion = station.GetNodeOrNull<CoastalSubmersion>("Submersion")
            ?? throw new InvalidOperationException("Patrol interaction needs a submersion observer.");
        _playerExclusion.Add(player.GetRid());
        if (_reticle == null) CreateReticle();
        if (_glasses == null) CreateGlasses();
        _player = player;
        _station = station;
        _restFov = player.Lens.Fov;
        _station.SummitLoaded += BindDoor;
        if (_station.Beacon != null) BindDoor();
    }

    private void BindDoor()
    {
        _door = _station.RequireFixture<PorchPressureDoor>(PorchDoorId);
        _door.BindAudio(_station.Audio);
        _door.Slammed += OnSlam;
        _door.TreeExiting += OnDoorLeaving;
    }

    private void CreateReticle()
    {
        var layer = new CanvasLayer { Name = "Observation", Layer = 2 };
        _reticle = new BinocularReticle { Name = "Reticle" };
        AddChild(layer);
        layer.AddChild(_reticle);
    }

    private void CreateGlasses()
    {
        _glasses = GD.Load<PackedScene>("res://game/storm_interaction/field_glasses.tscn").Instantiate<Node3D>();
        AddChild(_glasses);
        _glasses.Hide();
        var meshes = _glasses.FindChildren("*", "MeshInstance3D", true, false);
        _glassParts = new MeshInstance3D[meshes.Count];
        for (int i = 0; i < meshes.Count; i++) _glassParts[i] = (MeshInstance3D)meshes[i];
    }

    private Transform3D GlassesPose()
    {
        var lens = _player.Lens.GetGlobalTransformInterpolated();
        float amount = Mathf.Lerp(_previousObservation, ObservationAmount, (float)Engine.GetPhysicsInterpolationFraction());
        float lift = Mathf.SmoothStep(.06f, .93f, amount);
        float seat = Mathf.SmoothStep(.72f, 1, amount);
        var stowed = new Vector3(.020f, -.32f, -.235f);
        var hover = new Vector3(0, -.014f, -.135f);
        var eyepieces = new Vector3(0, -.008f, -.105f);
        var arc = new Vector3(0, -.021f, -.046f) * (4 * lift * (1 - lift));
        var offset = (stowed.Lerp(hover, lift) + arc).Lerp(eyepieces, seat);
        var tilt = new Basis(Vector3.Right, .48f * (1 - lift) - .058f * (lift - seat));
        return lens * new Transform3D(tilt, offset);
    }

    public override void _Process(double delta)
    {
        if (ObservationAmount > 0 && IsInstanceValid(_player)) _glasses.GlobalTransform = GlassesPose();
    }

    internal bool ObservationContact(KeeperHand hand, out KeeperHandContact contact)
    {
        var pose = GlassesPose();
        float sign = hand == KeeperHand.Left ? -1 : 1;
        var basis = KeeperArmSolver.SurfaceBasis(hand, pose.Basis.X * sign, pose.Basis.Y);
        contact = new(new Transform3D(basis, pose * new Vector3(sign * .077f, 0, -.006f)), KeeperGrip.Cylinder, .035f, 0);
        return true;
    }

    internal bool DoorContact(KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (!DoorInWorld) return false;
        contact = _door.PalmContact(hand, _player.GlobalPosition);
        return true;
    }

    internal PatrolInteractionChoice DoorChoice()
    {
        if (!DoorInWorld || _door.Opening >= GripHintOpeningLimit || !CanReachDoor() || PressureAtDoor() <= 0f
            || !_door.FacingGrip(_player.Lens, _playerExclusion)) return default;
        return PatrolInteractionChoice.Aim(Kind.PushDoor, _door, _door.GripPosition, _player.Lens, PorchDoorId);
    }

    internal bool CanContinue(Kind kind) => CanUseOnFoot && (kind == Kind.Observe ||
        kind == Kind.PushDoor && DoorInWorld && CanReachDoor() && PressureAtDoor() > 0f);

    // The grip rotates away from the inside operator as the door opens.
    private bool CanReachDoor() => _door.InReach(_player.Lens);

    private float PressureAtDoor() => _door.Pressure(_station.Ocean.SampleAt(_door.GlobalPosition).Velocity);

    internal void PresentInteraction(Kind held, bool gripFocused)
    {
        _held = held;
        if (DoorInWorld) _door.MarkGrip(gripFocused && _door.Opening < GripHintOpeningLimit);
    }

    internal void CancelInteraction()
    {
        PresentInteraction(Kind.None, false);
        if (ObservationAmount > 0f && IsInstanceValid(_player)) _player.Lens.Fov = _restFov;
        _previousObservation = 0;
        SetObservation(0f);
    }

    public override void _PhysicsProcess(double deltaSeconds)
    {
        if (!IsInstanceValid(_player)) return;
        float delta = (float)deltaSeconds;
        if (!CanUseOnFoot) CancelInteraction();
        if (DoorInWorld)
        {
            float pressure = PressureAtDoor();
            bool pushing = _held == Kind.PushDoor && CanReachDoor() && pressure > 0f;
            _door.Advance(delta, pressure, pushing, _player.GlobalPosition, _capsule);
        }
        _previousObservation = ObservationAmount;
        SetObservation(Mathf.MoveToward(ObservationAmount, _held == Kind.Observe ? 1f : 0f, delta / RaiseSeconds));
    }

    private void SetObservation(float amount)
    {
        if (amount == ObservationAmount) return;
        ObservationAmount = amount;
        if (IsInstanceValid(_reticle)) _reticle.SetRaised(amount);
        _glasses.Visible = amount > 0;
        // Once the eyepieces meet the lens, the existing optical mask supplies the view through them.
        uint layers = amount > .72f ? 1u << 17 : 1u;
        foreach (var mesh in _glassParts) mesh.Layers = layers;
    }

    private void OnDoorLeaving()
    {
        if (_held == Kind.PushDoor) _held = Kind.None;
        _door.MarkGrip(false);
        DoorLeaving?.Invoke(_door);
    }

    private void OnSlam(float strength)
    {
        if (!_player.HasControlInput) return;
        float distance = _door.GlobalPosition.DistanceTo(_player.GlobalPosition);
        float impact = strength * (1f - Mathf.SmoothStep(1.5f, ImpactReach, distance));
        if (impact > 0f) DoorSlam?.Invoke(impact);
    }

    public override void _ExitTree() => Unbind();

    internal void Unbind()
    {
        if (_player == null) return;
        CancelInteraction();
        _station.SummitLoaded -= BindDoor;
        if (IsInstanceValid(_door))
        {
            _door.Slammed -= OnSlam;
            _door.TreeExiting -= OnDoorLeaving;
        }
        _playerExclusion.Clear();
        _player = null;
        _station = null;
        _door = null;
    }
}
