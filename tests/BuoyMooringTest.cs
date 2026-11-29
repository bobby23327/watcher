using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public sealed partial class BuoyMooringTest : AsyncSceneTest
{
    private const string Use = "patrol_interact";
    private const string Tie = "voyage_tie";
    private const string Hook = "keeper_use_left";
    private const int HookHoldTicks = 30;
    private const float LaunchToRing = 7.9f;
    private const float BowStance = -3.47f;
    private const float SpawnClearance = .045f;
    private readonly string _savePath = $"user://buoy-mooring-test-{Guid.NewGuid():N}.json";
    private Main _game;
    private string _mooringId;
    private VoyageRuntime Voyage => _game.Voyage;
    private PatrolPlayer Player => _game.Player;
    private SurveyBoat Boat => Voyage.Boat;
    private VoyageBuoys Buoys => Voyage.GetNode<VoyageBuoys>("Buoys");
    private Marker3D Rack => Boat.GetNode<Marker3D>("Deck/BoatHookRack");
    private VoyageBuoyRing Ring => Buoys.RequireMooring(_mooringId);

    protected override async Task RunTest()
    {
        try
        {
            await OpenPatrol();
            _mooringId = Voyage.Chart.BuoyLayout.Placements.First(mark => mark.Kind == VoyageBuoyKind.MooringDrum).Id;
            await ApproachRing();
            await VerifyRack();
            await VerifyShortPressAndPause();
            await VerifySpeedAndVisibility();
            await AttachByHook();
            await VerifyLocker();
            await VerifyRestore();
            await VerifyTetherLoad();
            await Tap(Tie);
            Require(Boat.Mooring == BoatMooring.Free && Voyage.TiedBuoyId == null, "T did not release the restored buoy tether.");
        }
        finally
        {
            Send(Hook, false);
            await ClosePatrol();
            string path = ProjectSettings.GlobalizePath(_savePath);
            File.Delete(path);
            File.Delete(path + ".bak");
        }
        GD.Print("BuoyMooringTest passed: rack, cancellations, hook contact, locker, restore, dynamic tether and release.");
        Quit();
    }

    private async Task OpenPatrol()
    {
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = _savePath;
        Root.AddChild(_game);
        ulong started = Time.GetTicksMsec();
        while (Voyage.IsPlacing)
        {
            if (Time.GetTicksMsec() - started > 30_000) throw new TimeoutException("The saved voyage did not finish placing.");
            await Ticks(1);
        }
        await Ticks(3);
    }

    private async Task ClosePatrol()
    {
        if (!GodotObject.IsInstanceValid(_game)) return;
        foreach (var player in _game.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>()) player.Stop();
        foreach (var player in _game.FindChildren("*", "AudioStreamPlayer3D", true, false).OfType<AudioStreamPlayer3D>()) player.Stop();
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        _game = null;
        await ToSignal(this, SignalName.ProcessFrame);
        // Fixed-FPS runs still need wall time to drain the audio mixer before native shutdown.
        await Task.Delay(TimeSpan.FromMilliseconds(220));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private async Task ApproachRing()
    {
        _game.Station.SetWeatherPreset(WeatherPreset.DeadCalm);
        Buoys.SeekMooring(_mooringId);
        PlaceLaunchForHooking();
        Player.TakeHelm(Boat.Seat, Boat.Seat.GlobalRotation.Y, 0f);
        await Ticks(10);
        await Tap(Use);
        Require(!Player.Piloting, "E did not leave the helm at the mooring drum.");
        await Tap(Tie);
        Require(Boat.Mooring == BoatMooring.Free, "T attached directly to the floating drum.");
    }

    private void PlaceLaunchForHooking()
    {
        var ring = Ring;
        var lockerOffset = Buoys.LockerPosition(_mooringId) - ring.Position;
        var outward = (lockerOffset with { Y = 0f }).Normalized();
        var position = ring.Position + outward * LaunchToRing;
        position.Y = _game.Station.SeaHeightAt(new Vector2(position.X, position.Z));
        float yaw = Mathf.Atan2(outward.X, outward.Z);
        Boat.Place(position, yaw, new Vector2(ring.Velocity.X, ring.Velocity.Z), BoatMooring.Free, Vector2.Zero, 0f);
    }

    private async Task VerifyRack()
    {
        PlaceOnDeck(new Vector2(.88f, -1.73f), Rack.GlobalPosition);
        await Ticks(4);
        Require(Player.InteractionFocus.Kind == PatrolInteractionKind.TakeBoatHook,
            $"The rack did not become the focused target: {Player.InteractionFocus.Kind}.");
        await Tap(Use);
        Require(Voyage.CarryingBoatHook, "E did not take the physical hook from its rack.");
        await AimAtRing();
    }

    private async Task VerifyShortPressAndPause()
    {
        await Tap(Hook, holdTicks: 2);
        await Ticks(HookHoldTicks);
        Require(Boat.Mooring == BoatMooring.Free, "Releasing before contact left a queued hook attempt.");
        await AimAtRing();
        Send(Hook, true);
        await Ticks(4);
        PressEscape();
        Require(Paused, "Esc did not interrupt the hook stroke.");
        PressEscape();
        await Ticks(HookHoldTicks);
        Require(Boat.Mooring == BoatMooring.Free, "A held hook resumed automatically after pause.");
        Send(Hook, false);
    }

    private async Task VerifySpeedAndVisibility()
    {
        await AimAtRing();
        Boat.LinearVelocity = Ring.Velocity + Vector3.Back * 1.6f;
        Send(Hook, true);
        await Ticks(3);
        Boat.LinearVelocity = Ring.Velocity;
        await Ticks(HookHoldTicks);
        Require(Boat.Mooring == BoatMooring.Free, "A fast approach started an active hook stroke.");
        Send(Hook, false);

        await AimAtRing();
        var ring = Ring.Position;
        var block = new StaticBody3D { Position = ring.Lerp(Player.Lens.GlobalPosition, .22f) };
        block.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = .24f } });
        Root.AddChild(block);
        await Ticks(2);
        await Tap(Hook, HookHoldTicks);
        Require(Boat.Mooring == BoatMooring.Free, "The hook passed through a solid obstruction.");
        block.QueueFree();
        await Ticks(2);
    }

    private async Task AttachByHook()
    {
        await AimAtRing();
        Require(Player.Lens.GlobalPosition.DistanceTo(Ring.Position) > 3.2f,
            "The floating drum approach must exercise the extending shaft.");
        Transform3D departure = Boat.GlobalTransform;
        await Tap(Hook, HookHoldTicks);
        Require(Boat.Mooring == BoatMooring.TiedToBuoy && Voyage.TiedBuoyId == _mooringId,
            $"The visible hook did not catch the actual ring at {Player.Lens.GlobalPosition.DistanceTo(Ring.Position):F2} m.");
        Require(departure.Origin.DistanceTo(Boat.GlobalPosition) < .45f, "Buoy attachment moved the launch to a preset pose.");
        Require(!Boat.AxisLockLinearX && !Boat.AxisLockLinearZ && !Boat.AxisLockAngularY,
            "Buoy attachment engaged the shore-berth axis locks.");
        Require(Voyage.GetNode<MultiMeshInstance3D>("BuoyMooringRope").Visible, "The attached rope was not presented.");
    }

    private async Task VerifyRestore()
    {
        Require(Voyage.SaveNow(), "The buoy-moored voyage could not save.");
        var storage = new VoyageStorage(_savePath, Voyage.Chart);
        var saved = storage.Load().Snapshot;
        var tether = saved.Boat.BuoyMooring;
        Require(tether?.BuoyId == _mooringId && saved.Boat.Motion != null && saved.LastSafeBerthId == Voyage.Chart.HomeBerth.Id,
            "Save lost the tether, hull motion, or last safe shore berth.");
        RequireInvalidSave(storage, saved, tether with { LayoutRevision = "different-layout" });
        RequireInvalidSave(storage, saved, tether with { BuoyId = "missing-drum" });
        RequireInvalidSave(storage, saved, tether with { RopeLength = SurveyBoat.MaximumBuoyRopeLength + 1f });
        await ClosePatrol();
        await OpenPatrol();
        Require(Voyage.TiedBuoyId == tether.BuoyId && Boat.BuoyRopeLength == tether.RopeLength && !Player.Piloting,
            "Restore did not bind the same drum and rope length for a walking player.");
        Require(_game.Station.Ocean.Preset == WeatherPreset.DeadCalm, "Restore did not resume the saved sea conditions.");
    }

    private async Task VerifyLocker()
    {
        var lid = Ring.Body.GetNode<Node3D>("LockerLid");
        PlaceOnDeck(new Vector2(0f, BowStance), lid.GlobalPosition);
        await Ticks(3);
        float angle = lid.Rotation.X;
        await Tap(Use);
        Require(!Mathf.IsEqualApprox(lid.Rotation.X, angle), "E did not open the tied buoy's locker.");
    }

    private async Task VerifyTetherLoad()
    {
        const string Throttle = "survey_forward";
        Player.TakeHelm(Boat.Seat, Boat.Seat.GlobalRotation.Y, 0f);
        float initialYaw = Boat.GlobalRotation.Y;
        Boat.ApplyCentralImpulse(Boat.GlobalBasis * new Vector3(.65f, 0f, .76f) * (Boat.Mass * 2.6f));
        Send(Throttle, true);
        float peakTension = 0f;
        try
        {
            for (int i = 0; i < 100; i++)
            {
                await Ticks(1);
                Require(Boat.WakeInput.Throttle == 0f, "A buoy-moored launch applied propulsion.");
                peakTension = Mathf.Max(peakTension, Voyage.BuoyMooringTension);
            }
        }
        finally { Send(Throttle, false); }
        Require(peakTension is > 0f and <= 1f, "The slack tether did not carry a capped physical load.");
        Require(Mathf.Abs(Mathf.AngleDifference(initialYaw, Boat.GlobalRotation.Y)) > .015f,
            "The buoy tether did not let the launch swivel under load.");
    }

    private static void RequireInvalidSave(VoyageStorage storage, VoyageSnapshot saved, VoyageBuoyMooringState changed)
    {
        try { storage.Save(saved with { Boat = saved.Boat with { BuoyMooring = changed } }); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException($"Storage accepted an invalid buoy tether {changed}.");
    }

    private async Task AimAtRing()
    {
        // Each operation starts with the bow in reach while the untied launch continues to drift.
        PlaceLaunchForHooking();
        PlaceOnDeck(new Vector2(0f, BowStance), Ring.Position);
        await Ticks(3);
        Require(Player.Lens.GlobalPosition.DistanceTo(Ring.Position) < Rack.GetNode<BoatHook>("BoatHook").MaximumReach,
            "The launch drifted out of reach before the hook operation.");
    }

    private void PlaceOnDeck(Vector2 stance, Vector3 target)
    {
        float y = Boat.DeckProfile.FloorAt(stance.Y).Y + SpawnClearance;
        var feet = Boat.ToGlobal(new Vector3(stance.X, y, stance.Y));
        Vector3 direction = (target - feet - Vector3.Up * SurveyWalker.EyeHeight).Normalized();
        Player.PlaceVoyager(feet, Mathf.Atan2(-direction.X, -direction.Z), Mathf.Asin(direction.Y), Vector3.Zero);
    }

    private async Task Tap(string action, int holdTicks = 2)
    {
        Send(action, true);
        await Ticks(holdTicks);
        Send(action, false);
        await Ticks(3);
    }

    private static void Send(string action, bool pressed)
    {
        using var input = new InputEventAction { Action = action, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private static void PressEscape()
    {
        using var press = new InputEventKey { PhysicalKeycode = Key.Escape, Pressed = true };
        using var release = new InputEventKey { PhysicalKeycode = Key.Escape, Pressed = false };
        Input.ParseInputEvent(press);
        Input.ParseInputEvent(release);
        Input.FlushBufferedEvents();
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
