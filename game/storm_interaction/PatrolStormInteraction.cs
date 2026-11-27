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
    private readonly Godot.Collections.Array<Rid> _playerExclusion = new();
    private Kind _held;
    private float _restFov;
    internal float ObservationAmount { get; private set; }
    internal bool PushingDoor => _held == Kind.PushDoor;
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
        _door = station.RequireFixture<PorchPressureDoor>(PorchDoorId);
        _submersion = station.GetNodeOrNull<CoastalSubmersion>("Submersion")
            ?? throw new InvalidOperationException("Patrol interaction needs a submersion observer.");
        var audio = station.GetNodeOrNull<ImmersionAudio>("Soundscape/Immersion")
            ?? throw new InvalidOperationException("Patrol interaction needs an ambience bus.");
        _door.SetAmbienceBus(audio.AmbienceBus);
        _playerExclusion.Add(player.GetRid());
        if (_reticle == null) CreateReticle();
        _door.Slammed += OnSlam;
        _door.TreeExiting += OnDoorLeaving;
        _player = player;
        _station = station;
        _restFov = player.Lens.Fov;
    }

    private void CreateReticle()
    {
        var layer = new CanvasLayer { Name = "Observation", Layer = 2 };
        _reticle = new BinocularReticle { Name = "Reticle" };
        AddChild(layer);
        layer.AddChild(_reticle);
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
        SetObservation(Mathf.MoveToward(ObservationAmount, _held == Kind.Observe ? 1f : 0f, delta / RaiseSeconds));
    }

    private void SetObservation(float amount)
    {
        if (amount == ObservationAmount) return;
        ObservationAmount = amount;
        if (IsInstanceValid(_reticle)) _reticle.SetRaised(amount);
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
