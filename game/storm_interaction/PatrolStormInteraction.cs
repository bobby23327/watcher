using Godot;
using System;
using Kind = PatrolInteractionKind;

public partial class PatrolStormInteraction : Node
{
    private const string PorchDoorId = "lighthouse_porch_door";
    private const float ImpactReach = 7f;
    private const float GripHintOpeningLimit = 0.985f;
    private PatrolPlayer _player;
    private WatchStation _station;
    private PorchPressureDoor _door;
    private CapsuleShape3D _capsule;
    private CoastalSubmersion _submersion;
    private readonly Godot.Collections.Array<Rid> _playerExclusion = new();
    internal bool PushingDoor { get; private set; }
    internal bool PushComplete => DoorInWorld && _door.Opening >= GripHintOpeningLimit;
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
        _player = player;
        _station = station;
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

    internal bool CanContinue(Kind kind) => kind == Kind.PushDoor && CanUseOnFoot
        && DoorInWorld && CanReachDoor() && PressureAtDoor() > 0f;

    // The grip rotates away from the inside operator as the door opens.
    private bool CanReachDoor() => _door.InReach(_player.Lens);

    private float PressureAtDoor() => _door.Pressure(_station.Ocean.SampleAt(_door.GlobalPosition).Velocity);

    internal void PresentInteraction(Kind held, bool gripFocused)
    {
        PushingDoor = held == Kind.PushDoor;
        if (DoorInWorld) _door.MarkGrip(gripFocused && _door.Opening < GripHintOpeningLimit);
    }

    internal void CancelInteraction() => PresentInteraction(Kind.None, false);

    public override void _PhysicsProcess(double deltaSeconds)
    {
        if (!IsInstanceValid(_player)) return;
        if (!CanUseOnFoot) CancelInteraction();
        if (!DoorInWorld) return;
        float pressure = PressureAtDoor();
        bool pushing = PushingDoor && CanReachDoor() && pressure > 0f;
        _door.Advance((float)deltaSeconds, pressure, pushing, _player.GlobalPosition, _capsule);
    }

    private void OnDoorLeaving()
    {
        PushingDoor = false;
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
