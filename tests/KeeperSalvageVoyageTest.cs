using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperSalvageVoyageTest : WatchStartupTest
{
    private const string StowLeft = "keeper_stow_left", Interact = "patrol_interact";
    private const float LockerStandOff = .55f, StandClearance = .07f;
    private const float DropAboveWater = .8f, FloatDepthTolerance = .30f, RebaseTravel = 1200f;
    private const float FeetBelowWaterWhenDiving = 2.6f, DeckDropHeight = .22f, DeckRestoreTolerance = .16f;

    private KeeperHands Hands => Player.Hands;
    private RustedBox Locker => Station.FindChildren("*", "", true, false).OfType<RustedBox>().Single();

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            await WaitForControls();
            var item = await TakeWhileRadioIsStowed();
            var id = item.VoyageItemId!.Value;
            await DropWithRealInput(item, id);
            Require(Game.Voyage.SaveNow(), "Unable to save a voyage with dropped keeper salvage.");
            await ClosePatrol(keepSave: true);
            await OpenFromStartup();
            await WaitForControls();
            await ValidateResumedDrop(id);
            await CheckPadDrop(id);
            await CheckSurfaceRecovery();
            await CheckFrozenDropRebase();
            await CheckDeckSalvage();
        }
        finally { await ClosePatrol(); }
        GD.Print("Keeper salvage passed keyboard and pad drop, locker continuation, standing pickup, buoyancy, diving exclusion, surface pickup, origin rebase and deck continuation.");
        Quit();
    }

    private async Task<HandheldItem> TakeWhileRadioIsStowed()
    {
        var box = Locker;
        var forward = box.GlobalBasis * Vector3.Back;
        float yaw = Mathf.Atan2(-forward.X, -forward.Z);
        var feet = box.ToGlobal(new Vector3(0, 0, -LockerStandOff)) + Vector3.Up * StandClearance;
        Player.PlaceVoyager(feet, yaw, 0, Vector3.Zero);
        box.RestoreInventory(true, box.Contents.ToArray());
        await Until(() => Hands.GetHeld(KeeperHand.Right) is HurricaneLanternItem, "Gear did not reach the hands.");
        Hands.TransferAtHook(KeeperHand.Right, ChestHook.MiddleRight);
        var radio = Hands.GetHeld(KeeperHand.Left);
        Require(radio is MarineRadioItem, "Expected a radio in the left hand.");
        await Tap(StowLeft);
        await Until(() => Hands.GetHeld(KeeperHand.Left) == null, "The left hand was not emptied by stowing.");
        var item = box.Contents.Single(candidate => candidate.VoyageItemId == KeeperItemId.BiscuitTin);
        await AimAt(item.GlobalPosition);
        await Until(() => Player.InteractionFocus.Kind == PatrolInteractionKind.TakeBoxItem &&
            Player.InteractionFocus.TargetId == item.GetInstanceId(), "The biscuit tin was not reachable in the open locker.");
        await Tap(Interact);
        Require(Hands.GetHeld(KeeperHand.Left) == item && !box.Holds(item), "The empty hand did not take the item.");
        Require(Player.CaptureKeeper().Items.Any(row => row.Id == KeeperItemId.MarineRadio &&
            row.Location == KeeperItemLocation.Parked), "Taking salvage displaced the still-stowed radio.");
        return item;
    }

    private async Task DropWithRealInput(HandheldItem item, KeeperItemId id)
    {
        await Tap(StowLeft);
        Require(Hands.GetHeld(KeeperHand.Left) == item, "A short press discarded salvage without a free mount.");
        await InputEdge(StowLeft, true);
        await Frames(Engine.PhysicsTicksPerSecond);
        Require(Hands.GetHeld(KeeperHand.Left) == item, "The held command committed before its release.");
        await InputEdge(StowLeft, false);
        await Until(() => Capture(id).Location == KeeperItemLocation.Dropped, "Releasing a long stow press did not drop salvage.");
        Require(!ReferenceEquals(Hands.GetHeld(KeeperHand.Left), item), "Salvage is still in the hand after drop.");
        Require(item.GetParent() is KeeperSalvageBody, "Dropped item did not gain a real physical body.");
        await Frames(Engine.PhysicsTicksPerSecond);
    }

    private async Task ValidateResumedDrop(KeeperItemId id)
    {
        Require(Locker.OpenForSave && Locker.Contents.Count == 4 && Locker.Contents.Any(item => item is HealthTreatmentItem),
            "The voyage did not restore the open locker and its remaining contents.");
        Require(Capture(id).Location == KeeperItemLocation.Dropped, "Pickup state was duplicated or lost on continuation.");
        var body = BodyOf(id);
        var at = body.GlobalPosition;
        var feet = Player.GlobalPosition;
        Require(at.DistanceTo(feet) < 2f, "Dropped salvage did not resume close to its saved quay position.");
        await Until(() => Hands.CanTakeIntoHand(KeeperHand.Left, body.Item), "The resumed left hand was not free to receive salvage.");
        await AimAt(at);
        await Until(() => FocusedOn(body.Item),
            "Standing patrol could not focus the unobstructed dropped salvage.");
        await Tap(Interact);
        var restored = Capture(id);
        Require(restored.Location == KeeperItemLocation.Held && restored.Hand == KeeperHand.Left,
            $"Standing E did not retrieve {id} into the left hand. Location: {restored.Location}, focus: {Player.InteractionFocus.Kind}.");
        Require(Player.CaptureKeeper().Items.Length == Enum.GetValues<KeeperItemId>().Length,
            "The saved item ledger duplicated or lost an identity.");
    }

    private async Task CheckPadDrop(KeeperItemId id)
    {
        using var press = new InputEventJoypadButton { ButtonIndex = JoyButton.DpadLeft, Pressed = true };
        Root.PushInput(press, true);
        await Frames(Engine.PhysicsTicksPerSecond);
        Require(Capture(id).Location == KeeperItemLocation.Held, "Pad drop committed before its release.");
        using var release = new InputEventJoypadButton { ButtonIndex = JoyButton.DpadLeft };
        Root.PushInput(release, true);
        await Until(() => Capture(id).Location == KeeperItemLocation.Dropped, "Pad long press did not drop the left item.");
    }

    private async Task CheckSurfaceRecovery()
    {
        Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Unable to stage calm water.");
        var channel = Station.Coast.Island.Get("Layout").AsGodotDictionary()["boat_route"].AsVector3Array();
        var water = Station.Coast.Island.ToGlobal(channel[1]);
        var ids = new[] { KeeperItemId.SpareValve, KeeperItemId.FuseBox, KeeperItemId.Spanner, KeeperItemId.BiscuitTin };
        var positions = ids.Select((id, i) => (id, at: water + Vector3.Right * (i - 1.5f) * .5f))
            .ToDictionary(row => row.id, row => OverWater(row.at));
        StageDrops(positions);
        await Until(() => ids.All(id => Floats(BodyOf(id))), "Each of the four salvage models must float.");
        var target = BodyOf(KeeperItemId.Spanner);
        await CheckDivingExclusion(target);
        var feet = target.GlobalPosition + Vector3.Back * .75f;
        feet.Y = Station.SeaHeightAt(new(feet.X, feet.Z)) - SurveyWalker.WaterlineAtChest - .12f;
        Player.PlaceVoyager(feet, 0, 0, Vector3.Zero);
        await Until(() => Player.CurrentMedium == SurveyWalker.Medium.Surface, "Expected surface swimming.");
        await Until(SwimmingHandsAreFree, "Entering the water did not park the held gear.");
        await AimAt(target.GlobalPosition);
        await Until(() => Player.InteractionFocus.Kind == PatrolInteractionKind.TakeLooseItem, "No surface salvage focus.");
        var focused = (HandheldItem)GodotObject.InstanceFromId(Player.InteractionFocus.TargetId);
        // Free the right chest hook cleanly so surface pickup has an open hook while swimming.
        var before = Player.CaptureKeeper();
        var freedRows = before.Items.Select(row => row.Id switch
        {
            KeeperItemId.MarineRadio => new KeeperSavedItem(KeeperItemId.MarineRadio, KeeperItemLocation.Parked, KeeperHand.Left, KeeperHand.Left, ParkedOrder: 0),
            KeeperItemId.Compass => new KeeperSavedItem(KeeperItemId.Compass, KeeperItemLocation.Stowed, KeeperHand.Left, KeeperHand.Right),
            KeeperItemId.Lantern => new KeeperSavedItem(KeeperItemId.Lantern, KeeperItemLocation.Held, KeeperHand.Right, KeeperHand.Right, Lit: row.Lit),
            KeeperItemId.Marlinspike => new KeeperSavedItem(KeeperItemId.Marlinspike, KeeperItemLocation.Hook, Hook: ChestHook.MiddleRight),
            _ => row,
        }).ToArray();
        using (var freeHook = Player.PrepareKeeper(new KeeperVoyageState(before.BoxOpen, freedRows))) freeHook.Apply();
        await Until(SwimmingHandsAreFree, "Freeing the chest hook did not keep swimming hands free.");
        await Tap(Interact);
        Require(Capture(focused.VoyageItemId!.Value).Location == KeeperItemLocation.Hook, "Surface pickup must use an empty hook.");
        Require(SwimmingHandsAreFree(), "Swimming pickup occupied a propulsion hand.");
    }

    private async Task CheckDivingExclusion(KeeperSalvageBody target)
    {
        var feet = target.GlobalPosition + Vector3.Back * .75f;
        feet.Y = Station.SeaHeightAt(new(feet.X, feet.Z)) - FeetBelowWaterWhenDiving;
        Player.PlaceVoyager(feet, 0, 0, Vector3.Zero);
        await Until(() => Player.CurrentMedium == SurveyWalker.Medium.Diving, "Expected diving beneath floating salvage.");
        await AimAt(target.GlobalPosition);
        var id = target.Item.VoyageItemId!.Value;
        Require(!FocusedOn(target.Item), "Diving offered surface salvage.");
        await Tap(Interact);
        Require(Capture(id).Location == KeeperItemLocation.Dropped, "Diving E took surface salvage.");
    }

    private bool SwimmingHandsAreFree() =>
        Hands.GetHeld(KeeperHand.Left) == null && Hands.GetHeld(KeeperHand.Right) == null;

    private bool FocusedOn(HandheldItem item) => Player.InteractionFocus.Kind == PatrolInteractionKind.TakeLooseItem &&
        Player.InteractionFocus.TargetId == item.GetInstanceId();

    private async Task CheckFrozenDropRebase()
    {
        const KeeperItemId id = KeeperItemId.SpareValve;
        var distant = DistantWater();
        StageDrops(new Dictionary<KeeperItemId, Vector3> { [id] = OverWater(distant) });
        var frozen = Capture(id).Drop;
        Require(!BodyOf(id).Visible && BodyOf(id).Freeze, "The distant body was not frozen out of the active region.");
        await Frames(Engine.PhysicsTicksPerSecond);
        Require(Capture(id).Drop == frozen, "An inactive dropped item advanced in world space.");
        var origin = Game.Voyage.Origin;
        Player.PlaceVoyager(distant, 0, 0, Vector3.Zero);
        await Until(() => Game.Voyage.Origin != origin && BodyOf(id).Visible, "A return through an origin rebase did not resume the drop.");
        var active = Capture(id).Drop.Position;
        var offset = new Vector2((float)(active.X - frozen.Position.X), (float)(active.Z - frozen.Position.Z));
        Require(offset.Length() < .5f, "The resumed item changed chart positions across rebase.");
    }

    private async Task CheckDeckSalvage()
    {
        const KeeperItemId id = KeeperItemId.BiscuitTin;
        var boat = Game.Voyage.Boat;
        var deck = boat.DeckExit.GlobalPosition;
        Player.PlaceVoyager(deck, boat.GlobalRotation.Y, 0, Vector3.Zero);
        StageDrops(new Dictionary<KeeperItemId, Vector3> { [id] = deck + Vector3.Up * DeckDropHeight });
        await Until(() => Capture(id).Drop is { BoatRelative: true }, "Salvage resting on deck did not save hull-local coordinates.");
        Require(Game.Voyage.SaveNow(), "Saving deck salvage failed.");
        var saved = Capture(id).Drop;
        await ClosePatrol(keepSave: true);
        await OpenFromStartup();
        await WaitForControls();
        var target = BodyOf(id);
        var local = Game.Voyage.Boat.ToLocal(target.GlobalPosition);
        var expected = new Vector3((float)saved.Position.X, saved.Position.Y, (float)saved.Position.Z);
        Require(local.DistanceTo(expected) < DeckRestoreTolerance, "Continuing the voyage displaced loose salvage off its saved deck mount.");
    }

    private Vector3 DistantWater()
    {
        foreach (var direction in new[] { Vector3.Forward, Vector3.Right, Vector3.Back, Vector3.Left })
        {
            var near = Player.GlobalPosition + direction * RebaseTravel;
            var chart = Game.Voyage.ChartPosition(near);
            if (Game.Voyage.Chart.Bounds.HasPoint(new((float)chart.X, (float)chart.Z)) &&
                Station.Ocean.Sea.MeanDepthAt(new(near.X, near.Z)) > 2f) return near;
        }
        throw new InvalidOperationException("The harbour fixture has no charted water past the origin threshold.");
    }

    private void StageDrops(IReadOnlyDictionary<KeeperItemId, Vector3> positions)
    {
        var state = Player.CaptureKeeper();
        var rows = state.Items.Select(row => positions.TryGetValue(row.Id, out var at) ? DropRow(row.Id, at) : row).ToArray();
        using var restore = Player.PrepareKeeper(new KeeperVoyageState(true, rows));
        restore.Apply();
    }

    private KeeperSavedItem DropRow(KeeperItemId id, Vector3 at) => new(id, KeeperItemLocation.Dropped,
        Drop: new(Game.Voyage.SaveSalvagePosition(at), new(0f, 0f, 0f, 1f), default, default, false, false));

    private Vector3 OverWater(Vector3 at)
    {
        at.Y = Station.SeaHeightAt(new(at.X, at.Z)) + DropAboveWater;
        return at;
    }

    private bool Floats(KeeperSalvageBody body)
    {
        var at = body.GlobalPosition;
        return body.FloatSupport > 0 && Mathf.Abs(at.Y - Station.SeaHeightAt(new(at.X, at.Z))) < FloatDepthTolerance;
    }

    private KeeperSalvageBody BodyOf(KeeperItemId id) => Station
        .FindChildren("*", "", true, false).OfType<KeeperSalvageBody>().Single(drop => drop.Item?.VoyageItemId == id);

    private KeeperSavedItem Capture(KeeperItemId id) => Player.CaptureKeeper().Items.Single(row => row.Id == id);

    private Task WaitForControls() => Until(() => Game.Voyage.AllowsHandInput,
        "Voyage startup never released the patrol hand controls.");

    private async Task InputEdge(string action, bool pressed)
    {
        using var input = new InputEventAction { Action = action, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
        await Frames(2);
    }

    private async Task Frames(int count)
    {
        for (int index = 0; index < count; index++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task Until(Func<bool> ready, string failure)
    {
        const int TimeoutSeconds = 8;
        for (int frame = 0; frame < TimeoutSeconds * Engine.PhysicsTicksPerSecond; frame++)
        {
            if (ready()) return;
            await Frames(1);
        }
        throw new TimeoutException(failure);
    }
}
