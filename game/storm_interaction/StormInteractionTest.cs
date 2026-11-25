using Godot;
using System;
using System.Threading.Tasks;

public partial class StormInteractionTest : AsyncSceneTest
{
    private const float Step = 1f / 60f;
    private const string Interact = "patrol_interact";
    private WatchStation _station;
    private PatrolPlayer _player;
    private PatrolStormInteraction _interaction;
    private PorchPressureDoor _door;
    private Node3D _porch;
    private int _slams;

    protected override async Task RunTest()
    {
        using var key = new InputEventKey { PhysicalKeycode = Key.E, Pressed = true };
        using var pad = new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.X, Pressed = true };
        Expect(key.IsAction(Interact) && pad.IsAction(Interact), "Keyboard E and the west face button must both operate the door.");
        _station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        _player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        _interaction = new PatrolStormInteraction();
        Root.AddChild(_station);
        Root.AddChild(_player);
        Root.AddChild(_interaction);
        _player.ConfigureWater(_station.SeaHeightAt);
        _player.SetControlled(false);
        _interaction.Bind(_player, _station);
        _interaction.SetPhysicsProcess(false);
        _interaction.SetControlled(true);
        _interaction.DoorSlam += CountSlam;
        _door = _station.RequireFixture<PorchPressureDoor>("lighthouse_porch_door");
        _porch = _door.GetParentNode3D();
        await ToSignal(this, SignalName.PhysicsFrame);
        await CheckPressureAndRelease();
        await CheckPassage();
        CheckObservationAndFocus();
        GD.Print("Porch interaction passed: pressure, release, clearance, two-way passage and observation.");
        Quit();
    }

    private void CountSlam(float force) => _slams++;

    public override void _Finalize()
    {
        if (_interaction != null) _interaction.DoorSlam -= CountSlam;
        base._Finalize();
    }

    private async Task CheckPressureAndRelease()
    {
        Place(6.10f);
        Advance(120);
        Expect(_door.Opening > 0.99f, "Fair-weather passage must start open.");
        _station.Ocean.SetConditions(new AirConditions(234, 24, 40));
        Advance(120);
        Expect(_door.Opening < 0.01f && _slams == 1, "Closing wind must seat the leaf once.");
        await ToSignal(this, SignalName.PhysicsFrame);
        Expect(!ClearAcrossThreshold(), "The closed iron door must block the opening.");
        Input.ActionPress(Interact);
        Advance(32);
        Expect(_door.Opening is > 0.1f and < 0.6f, "Pushing should move the solid leaf gradually.");
        Input.ActionRelease(Interact);
        Advance(90);
        Expect(_door.Opening < 0.01f && _slams == 2, "Letting go early must slam the door.");
    }

    private async Task CheckPassage()
    {
        Input.ActionPress(Interact);
        Advance(165);
        Expect(_door.Opening > 0.99f, "A sustained push must fully open the door.");
        Input.ActionRelease(Interact);
        Advance(36);
        Expect(_door.Opening > 0.99f, "Completing the push must leave time to cross.");
        await ToSignal(this, SignalName.PhysicsFrame);
        Expect(ClearAcrossThreshold(), "The old baked leaf must leave the opening with its collider.");
        await WalkThrough(3.1f);
        Advance(180);
        Expect(_door.Opening < 0.01f, "Door must close after the player clears the jamb.");
        FaceGrip();
        Input.ActionPress(Interact);
        Advance(170);
        Input.ActionRelease(Interact);
        Place(4.14f);
        Advance(200);
        Expect(_door.Opening > 0.1f, "A player occupying the doorway must stop the return stroke.");
        await WalkThrough(6.0f);
        Advance(120);
        Expect(_door.Opening < 0.01f, "Return stroke must resume when the player leaves.");
    }

    private async Task WalkThrough(float targetZ)
    {
        for (int i = 0; i < 135; ++i)
        {
            float difference = targetZ - _porch.ToLocal(_player.GlobalPosition).Z;
            if (Mathf.Abs(difference) < 0.08f) return;
            await ToSignal(this, SignalName.PhysicsFrame);
            _player.Step(_porch.GlobalBasis.Z * Mathf.Sign(difference), false, Step);
            _player.Lens.GlobalPosition = _player.EyePosition();
            Advance(1);
        }
        throw new InvalidOperationException($"Patrol capsule stalled at {_porch.ToLocal(_player.GlobalPosition)}.");
    }

    private void CheckObservationAndFocus()
    {
        var reticle = _interaction.GetNode<BinocularReticle>("Observation/Reticle");
        Place(8);
        Input.ActionPress(Interact);
        Advance(24);
        Expect(_interaction.ObservationAmount == 1f && reticle.Visible, "Holding interact should show the binocular reticle.");
        _interaction.SetControlled(false);
        Expect(!reticle.Visible, "Releasing patrol control must clear the binocular reticle immediately.");
        Advance(90);
        Expect(_door.Opening < 0.01f, "Releasing patrol control must preserve wind pressure.");
        _interaction.SetControlled(true);
        Advance(24);
        Expect(_interaction.ObservationAmount == 0f, "Resuming with a held key should not restart observation.");
        Input.ActionRelease(Interact);
        Advance(1);
        Input.ActionPress(Interact);
        Advance(24);
        var shore = _player.EyePosition();
        float sea = _station.SeaHeightAt(new(shore.X, shore.Z));
        _player.PlaceEye(new Vector3(shore.X, sea - 1f, shore.Z));
        Expect(_player.CurrentMedium == SurveyWalker.Medium.Diving, "Submerged placement must enter diving.");
        Advance(1);
        Expect(_interaction.ObservationAmount == 0f && !reticle.Visible, "Diving must lower the binoculars and clear the reticle.");
        Input.ActionRelease(Interact);
        _player.PlaceEye(shore);
        _station.Ocean.SetConditions(new AirConditions(234, 4, 0));
        Advance(90);
        Expect(_door.Opening > 0.99f, "Calm conditions must restore the original patrol passage.");
    }

    private bool ClearAcrossThreshold()
    {
        using var ray = PhysicsRayQueryParameters3D.Create(_porch.ToGlobal(new(0, 1.5f, 4.65f)),
            _porch.ToGlobal(new(0, 1.5f, 3.6f)));
        return _porch.GetWorld3D().DirectSpaceState.IntersectRay(ray).Count == 0;
    }

    private void Place(float z)
    {
        _player.PlaceEye(_porch.ToGlobal(new Vector3(0, 0.045f + SurveyWalker.EyeHeight, z)));
        _player.Lens.GlobalPosition = _player.EyePosition();
        FaceGrip();
    }

    private void FaceGrip() => _player.Lens.LookAt(_porch.ToGlobal(new(0.18f, 1.11f, 4.12f)));

    private void Advance(int frames)
    {
        for (int i = 0; i < frames; i++) _interaction._PhysicsProcess(Step);
    }

    private static void Expect(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
