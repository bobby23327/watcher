using Godot;
using System;

public partial class PatrolStormInteraction : Node
{
    private enum Use { Free, Door, Binoculars, WaitForRelease }
    private const string ActionName = "patrol_interact";
    private const float RaiseSeconds = 0.22f;
    private const float ImpactReach = 7f;
    private PatrolPlayer _player;
    private WatchStation _station;
    private PorchPressureDoor _door;
    private CapsuleShape3D _capsule;
    private CoastalSubmersion _submersion;
    private readonly BinocularReticle _reticle = new() { Name = "Reticle" };
    private readonly Godot.Collections.Array<Rid> _playerExclusion = new();
    private Use _use;
    private bool _controlled;
    internal float ObservationAmount { get; private set; }
    internal event Action<float> DoorSlam;

    internal void Bind(PatrolPlayer player, WatchStation station)
    {
        if (_player != null) throw new InvalidOperationException("Storm interaction is already bound.");
        _player = player ?? throw new ArgumentNullException(nameof(player));
        _station = station ?? throw new ArgumentNullException(nameof(station));
        if (!InputMap.HasAction(ActionName)) throw new InvalidOperationException($"Missing input action {ActionName}.");
        _capsule = player.GetNode<CollisionShape3D>("Shape").Shape as CapsuleShape3D
            ?? throw new InvalidOperationException("The porch door needs the patrol capsule dimensions.");
        _door = station.RequireFixture<PorchPressureDoor>("lighthouse_porch_door");
        _playerExclusion.Add(player.GetRid());
        _door.SetAmbienceBus(station.GetNode<ImmersionAudio>("Soundscape/Immersion").AmbienceBus);
        _door.Slammed += OnSlam;
        _submersion = station.GetNode<CoastalSubmersion>("Submersion");
        var opticsLayer = new CanvasLayer { Name = "Observation", Layer = 2 };
        AddChild(opticsLayer);
        opticsLayer.AddChild(_reticle);
    }

    internal void SetControlled(bool active)
    {
        _controlled = active;
        _use = Input.IsActionPressed(ActionName) ? Use.WaitForRelease : Use.Free;
        SetObservation(0);
        _door.MarkGrip(false);
    }

    public override void _ExitTree()
    {
        if (GodotObject.IsInstanceValid(_door)) _door.Slammed -= OnSlam;
    }

    public override void _PhysicsProcess(double deltaSeconds)
    {
        if (_player == null) return;
        float delta = (float)deltaSeconds;
        float pressure = _door.Pressure(_station.Ocean.SampleAt(_door.GlobalPosition).Velocity);
        bool diving = _player.CurrentMedium == SurveyWalker.Medium.Diving || _submersion.IsSubmerged;
        bool facing = _controlled && !diving && pressure > 0f && _door.FacingGrip(_player.Lens, _playerExclusion);
        if (diving) _use = Input.IsActionPressed(ActionName) ? Use.WaitForRelease : Use.Free;
        else if (_controlled) ReadUse(facing);
        _door.MarkGrip(facing && (_use is Use.Door or Use.Free) && _door.Opening < 0.985f);
        _door.Advance(delta, pressure, _use == Use.Door, _player.GlobalPosition, _capsule);
        SetObservation(diving ? 0f : Mathf.MoveToward(ObservationAmount, _use == Use.Binoculars ? 1f : 0f, delta / RaiseSeconds));
    }

    private void SetObservation(float amount)
    {
        if (amount == ObservationAmount) return;
        ObservationAmount = amount;
        _reticle.SetRaised(amount);
    }

    private void ReadUse(bool facing)
    {
        if (!Input.IsActionPressed(ActionName))
            _use = Use.Free;
        else if (_use == Use.Free)
            _use = facing ? Use.Door : Use.Binoculars;
        else if (_use == Use.Door && !_door.InReach(_player.Lens))
            _use = Use.WaitForRelease;
    }

    private void OnSlam(float strength)
    {
        if (!_controlled) return;
        float distance = _door.GlobalPosition.DistanceTo(_player.GlobalPosition);
        float impact = strength * (1f - Mathf.SmoothStep(1.5f, ImpactReach, distance));
        if (impact > 0f) DoorSlam?.Invoke(impact);
    }
}
