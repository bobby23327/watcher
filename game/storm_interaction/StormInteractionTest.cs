using Godot;
using System;
using System.Threading.Tasks;

public partial class StormInteractionTest : AsyncSceneTest
{
    private const float Step = 1f / 60f;
    private const string Interact = "patrol_interact";
    private const float GaleSpeed = 24f, GaleRain = 40f, ClearRain = 0f;
    private const float ExteriorGripDistance = 2.15f, InteriorGripDistance = 0.70f, StanceClearance = 0.045f;
    private WatchStation _station;
    private PatrolPlayer _player;
    private PatrolStormInteraction _interaction;
    private PatrolInteraction _controls;
    private PorchPressureDoor _door;
    private Node3D _porch;
    private int _slams;

    protected override async Task RunTest()
    {
        BindPatrol();
        try
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            await CheckPressureAndRelease();
            await CheckPassage();
            CheckObservationAndFocus();
            CheckRadioFocus();
        }
        finally { await ReleasePatrol(); }
        GD.Print("Porch interaction passed: pressure, release, clearance, two-way passage and observation.");
        Quit();
    }

    private void BindPatrol()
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
        _player.SetPhysicsProcess(false);
        _player.SetProcess(false);
        _interaction.Bind(_player, _station);
        _interaction.SetPhysicsProcess(false);
        _controls = new(_player, _station, _interaction);
        _interaction.DoorSlam += CountSlam;
        _door = _station.RequireFixture<PorchPressureDoor>("lighthouse_porch_door");
        _porch = _door.GetParentNode3D();
    }

    private void CountSlam(float force) => _slams++;

    private async Task ReleasePatrol()
    {
        SendUse(false);
        _controls.Dispose();
        _interaction.DoorSlam -= CountSlam;
        _interaction.Unbind();
        _interaction.QueueFree();
        _player.QueueFree();
        _station.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        await ToSignal(this, SignalName.ProcessFrame);
        // Compressed audio is retired by the mixer on elapsed wall time.
        await Task.Delay(TimeSpan.FromMilliseconds(220));
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private async Task CheckPressureAndRelease()
    {
        Place(_door.Position.Z + ExteriorGripDistance / _porch.GlobalBasis.Z.Length());
        SetPorchWind(Vector3.Forward, HorizontalWind.FairSpeed, ClearRain);
        Advance(120);
        Expect(_door.Opening > 0.99f, "Fair-weather passage must start open.");
        SetPorchWind(Vector3.Back, GaleSpeed, GaleRain);
        Advance(120);
        Expect(_door.Opening > 0.99f, "An outward gale must leave the passage open.");
        SetPorchWind(Vector3.Forward, GaleSpeed, GaleRain);
        Advance(120);
        Expect(_door.Opening < 0.01f && _slams == 1, $"Closing wind must seat the leaf once, opening {_door.Opening:F3}, slams {_slams}.");
        await ToSignal(this, SignalName.PhysicsFrame);
        Expect(!ClearAcrossThreshold(), "The closed iron door must block the opening.");
        SendUse(true);
        Advance(32);
        Expect(_player.InteractionFocus.Kind == PatrolInteractionKind.PushDoor && _player.InteractionFocus.Engaged,
            "The door focus must report the active push.");
        Expect(_door.Opening is > 0.1f and < 0.6f, "Pushing should move the solid leaf gradually.");
        SendUse(false);
        Advance(90);
        Expect(_door.Opening < 0.01f && _slams == 2, "Letting go early must slam the door.");
    }

    private async Task CheckPassage()
    {
        SendUse(true);
        Advance(165);
        Expect(_door.Opening > 0.99f, "A sustained push must fully open the door.");
        SendUse(false);
        Advance(36);
        Expect(_door.Opening > 0.99f, "Completing the push must leave time to cross.");
        await ToSignal(this, SignalName.PhysicsFrame);
        Expect(ClearAcrossThreshold(), "The old baked leaf must leave the opening with its collider.");
        await WalkThrough(3.1f);
        Advance(180);
        Expect(_door.Opening < 0.01f, "Door must close after the player clears the jamb.");
        await CheckReturnPassage();
    }

    private async Task CheckReturnPassage()
    {
        // The grip travels away from the inside operator as this outward-opening leaf turns.
        await WalkThrough(_door.Position.Z - InteriorGripDistance / _porch.GlobalBasis.Z.Length());
        FaceGrip();
        Expect(_door.FacingGrip(_player.Lens, new() { _player.GetRid() }), "The grip must be reachable from inside the porch.");
        SendUse(true);
        Advance(170);
        Expect(_door.Opening > 0.99f, $"The push from inside reached only {_door.Opening:F3}.");
        SendUse(false);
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
            _player.Step(_porch.GlobalBasis.Z.Normalized() * Mathf.Sign(difference), false, Step);
            _player.Lens.GlobalPosition = _player.EyePosition();
            Advance(1);
        }
        throw new InvalidOperationException($"Patrol capsule stalled at {_porch.ToLocal(_player.GlobalPosition)}.");
    }

    private void CheckObservationAndFocus()
    {
        var reticle = _interaction.GetNode<BinocularReticle>("Observation/Reticle");
        Place(8);
        SendUse(true);
        Advance(24);
        Expect(_interaction.ObservationAmount == 1f && reticle.Visible, "Holding interact should show the binocular reticle.");
        _controls.Cancel();
        Expect(!reticle.Visible, "Releasing patrol control must clear the binocular reticle immediately.");
        Advance(90);
        Expect(_door.Opening < 0.01f, "Releasing patrol control must preserve wind pressure.");
        Advance(24);
        Expect(_interaction.ObservationAmount == 0f, "Resuming with a held key should not restart observation.");
        SendUse(false);
        Advance(1);
        SendUse(true);
        Advance(24);
        var shore = _player.EyePosition();
        float sea = _station.SeaHeightAt(new(shore.X, shore.Z));
        _player.PlaceEye(new Vector3(shore.X, sea - 1f, shore.Z));
        Expect(_player.CurrentMedium == SurveyWalker.Medium.Diving, "Submerged placement must enter diving.");
        Advance(1);
        Expect(_interaction.ObservationAmount == 0f && !reticle.Visible, "Diving must lower the binoculars and clear the reticle.");
        SendUse(false);
        _player.PlaceEye(shore);
        SetPorchWind(Vector3.Forward, HorizontalWind.FairSpeed, ClearRain);
        Advance(90);
        Expect(_door.Opening > 0.99f, "Calm conditions must restore the original patrol passage.");
    }

    private bool ClearAcrossThreshold()
    {
        using var ray = PhysicsRayQueryParameters3D.Create(_porch.ToGlobal(new(0, 1.5f, 4.65f)),
            _porch.ToGlobal(new(0, 1.5f, 3.6f)));
        return _porch.GetWorld3D().DirectSpaceState.IntersectRay(ray).Count == 0;
    }

    private void CheckRadioFocus()
    {
        var first = new Node3D();
        var next = new Node3D();
        _station.AddChild(first);
        _station.AddChild(next);
        var target = first;
        var stage = PatrolInteractionKind.ListenRadio;
        var executed = PatrolInteractionKind.None;
        _controls.AttachRadio(() => new(stage, target), kind => (executed, stage) = (kind, PatrolInteractionKind.RecordRadio));
        Advance(1);
        Expect(_player.InteractionFocus.TargetId == first.GetInstanceId(), "The radio should take focus from ambient observation.");
        SendUse(true);
        target = next;
        Advance(1);
        SendUse(false);
        Expect(executed == PatrolInteractionKind.None, "A queued press must not jump to a different radio.");
        SendUse(true);
        Advance(1);
        SendUse(false);
        Expect(executed == PatrolInteractionKind.ListenRadio && _player.InteractionFocus.Kind == PatrolInteractionKind.RecordRadio,
            "The radio command must advance the focus action at the same target.");
        next.Free();
        Expect(_player.InteractionFocus.Kind == PatrolInteractionKind.None, "A departing radio must clear its focus immediately.");
        first.Free();
    }

    private void Place(float z)
    {
        var floor = _porch.ToGlobal(new Vector3(0, 0, z));
        _player.PlaceEye(floor + Vector3.Up * (StanceClearance + SurveyWalker.EyeHeight));
        _player.Lens.GlobalPosition = _player.EyePosition();
        FaceGrip();
    }

    private void FaceGrip() => _player.Lens.LookAt(_door.GetNode<CollisionShape3D>("Wheel").GlobalPosition);

    private void SetPorchWind(Vector3 localFlow, float speed, float rain)
    {
        var velocity = (_porch.GlobalBasis * localFlow).Normalized();
        float bearing = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(-velocity.X, velocity.Z)), 360f);
        _station.Ocean.SetConditions(new AirConditions(bearing, speed, rain));
        var sample = _station.Ocean.SampleAt(_door.GlobalPosition).Velocity;
        GD.Print($"Porch wind from {bearing:F1}°, velocity at hinge {sample}, leaf pressure {_door.Pressure(sample):F3}.");
    }

    private void Advance(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _controls.Step();
            _interaction._PhysicsProcess(Step);
        }
    }

    private void SendUse(bool pressed)
    {
        _controls.Step();
        using var key = new InputEventKey { PhysicalKeycode = Key.E, Pressed = pressed };
        _controls.Receive(key, true);
    }

    private static void Expect(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
