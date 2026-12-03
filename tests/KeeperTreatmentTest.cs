using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Keeper;

public partial class KeeperTreatmentTest : WatchStartupTest
{
    private const string CotPath = "LighthouseSite/Quarters/WatchRoom/IronBed/RestPoint";
    private const string Interact = "patrol_interact", UseLeft = "keeper_use_left";
    private const KeeperHand Left = KeeperHand.Left;
    private const float Injury = 60f, DressingDose = 25f, StanceClearance = .07f;
    private const float LockerStandoff = .53f, CotStandoff = .55f;
    private RustedBox Locker => Station.FindChildren("*", "", true, false).OfType<RustedBox>().Single();

    protected override async Task RunTest()
    {
        try
        {
            await OpenFromStartup();
            await WaitFor(() => Player.HasControlInput, "Patrol control did not become available.");
            var dressing = await TakeDressing();
            var equipped = Player.CaptureKeeper();
            await UseDressing(dressing);
            CheckRestoration(dressing, equipped);
            await RestAtCot();
        }
        finally { await ClosePatrol(); }
        GD.Print("Keeper treatments passed pickup and hand use, consumed and legacy saves, and resting at the WATCH cot.");
        Quit();
    }

    private async Task<HealthTreatmentItem> TakeDressing()
    {
        var box = Locker;
        var dressing = box.Contents.OfType<HealthTreatmentItem>().Single();
        box.RestoreInventory(open: true, box.Contents.ToArray());
        FaceDressing(box, dressing);
        await WaitFor(() => Player.HasCurrentFloor, "The keeper did not settle beside the locker.");
        await Tap("keeper_stow_left");
        await WaitFor(() => Player.Hands.CanTakeIntoHand(Left, dressing), "The left hand never became free to take the dressing.");
        await AimAt(dressing.GlobalPosition);
        await ToSignal(this, SignalName.PhysicsFrame);
        RequireDressingFocus(box, dressing);
        await Tap(Interact);
        Require(Player.Hands.GetHeld(Left) == dressing && !box.Holds(dressing), "The field dressing did not transfer into the hand.");
        return dressing;
    }

    private void FaceDressing(RustedBox box, HealthTreatmentItem dressing)
    {
        var feet = box.ToGlobal(new(0f, 0f, -LockerStandoff)) + Vector3.Up * StanceClearance;
        var view = dressing.GlobalPosition - feet - Vector3.Up * Player.PostureHeight;
        float yaw = Mathf.Atan2(-view.X, -view.Z);
        float pitch = Mathf.Atan2(view.Y, new Vector2(view.X, view.Z).Length());
        Player.PlaceVoyager(feet, yaw, pitch, Vector3.Zero);
    }

    private void RequireDressingFocus(RustedBox box, HealthTreatmentItem dressing)
    {
        var lens = Player.Lens;
        var aim = PatrolInteractionChoice.Aim(PatrolInteractionKind.TakeBoxItem, dressing, dressing.GlobalPosition, lens, "dressing");
        var focus = Player.InteractionFocus;
        var target = focus.TargetId == 0 ? null : GodotObject.InstanceFromId(focus.TargetId) as Node;
        string sample = $"locker-local eye {box.ToLocal(lens.GlobalPosition):F3}, dressing {box.ToLocal(dressing.GlobalPosition):F3}, " +
            $"distance {Mathf.Sqrt(aim.DistanceSquared):F3} m, facing {aim.Facing:F4}, focus {focus.Kind} ({target?.Name})";
        if (!box.CanTake(Player, dressing))
            throw new InvalidOperationException($"Cannot reach the dressing with the actual lens. {sample}, blocker {DressingBlocker(dressing)}.");
        Require(focus.Kind == PatrolInteractionKind.TakeBoxItem && focus.TargetId == dressing.GetInstanceId(),
            $"The locker offered a different interaction while aiming at the dressing. {sample}.");
        GD.Print($"Field dressing pickup: {sample}.");
    }

    private string DressingBlocker(HealthTreatmentItem dressing)
    {
        var exclude = new Godot.Collections.Array<Rid> { Player.GetRid() };
        using var nativeExclude = (Godot.Collections.Array)exclude;
        using var query = PhysicsRayQueryParameters3D.Create(Player.Lens.GlobalPosition, dressing.GlobalPosition,
            Player.CollisionMask, exclude);
        query.HitFromInside = true;
        using var hit = Player.GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.TryGetValue("collider", out var collider) && collider.AsGodotObject() is Node node
            ? node.GetPath().ToString() : "none";
    }

    private async Task UseDressing(HealthTreatmentItem dressing)
    {
        await Tap(UseLeft);
        Require(Player.Vitals.Health == KeeperVitals.FullHealth && Player.Hands.GetHeld(Left) == dressing,
            "A healthy keeper spent the field dressing.");
        Player.Vitals.ApplyDamage(Injury);
        await Tap(UseLeft);
        float afterTreatment = KeeperVitals.FullHealth - Injury + DressingDose;
        Require(Player.Vitals.Health == afterTreatment && Player.Hands.GetHeld(Left) == null,
            "The held field dressing did not heal its authored amount and leave the hand.");
        await Tap(UseLeft);
        Require(Player.Vitals.Health == afterTreatment && DressingRow(Player.CaptureKeeper()).Location == KeeperItemLocation.Consumed,
            "A second use healed again or lost the consumed disposition.");
    }

    private void CheckRestoration(HealthTreatmentItem dressing, KeeperVoyageState equipped)
    {
        Require(Game.Voyage.SaveNow(), "Could not save the voyage after using the field dressing.");
        var storage = new VoyageStorage(SavePath, Game.Voyage.Chart);
        var saved = storage.Load().Snapshot.Keeper;
        Require(DressingRow(saved).Location == KeeperItemLocation.Consumed, "The voyage did not persist the consumed field dressing.");
        RestoreInventory(equipped);
        Require(Player.Hands.GetHeld(Left) == dressing, "An earlier snapshot failed to restore the equipped field dressing.");
        var legacy = equipped with { Items = equipped.Items.Where(item => item.Id != KeeperItemId.FieldDressing).ToArray() };
        RestoreInventory(legacy);
        Require(Locker.Holds(dressing), "Loading a legacy item roster failed to add a field dressing to the locker.");
        RestoreInventory(saved);
        Require(!Locker.Holds(dressing) && !dressing.IsVisibleInTree() && Player.Hands.GetEquipped(Left) != dressing,
            "An already-consumed field dressing reappeared after restore.");
    }

    private void RestoreInventory(KeeperVoyageState state)
    {
        using var restore = Player.PrepareKeeper(state);
        restore.Apply();
    }

    private async Task RestAtCot()
    {
        Station.RequestFacility(CotPath);
        await WaitFor(() => Station.HasNode(CotPath), "The WATCH cot did not stream in.");
        var cot = Station.GetNode<Marker3D>(CotPath);
        var feet = cot.ToGlobal(new(-CotStandoff, StanceClearance - cot.Position.Y, 0f));
        Player.PlaceEye(feet + Vector3.Up * Player.PostureHeight);
        await AimAt(cot.GlobalPosition);
        await WaitFor(() => Player.InteractionFocus.Kind == PatrolInteractionKind.RestAtCot, "The bedside rest interaction was not offered.");
        int cards = Game.Voyage.Supplies.SaveCards;
        await Tap(Interact);
        Require(Player.Vitals.Health == KeeperVitals.FullHealth && Game.Voyage.Supplies.SaveCards == cards,
            "Resting did not restore full health independently of save cards.");
    }

    private static KeeperSavedItem DressingRow(KeeperVoyageState state) =>
        state.Items.Single(item => item.Id == KeeperItemId.FieldDressing);

    private async Task WaitFor(Func<bool> ready, string failure)
    {
        const ulong TimeoutMilliseconds = 12000;
        ulong start = Time.GetTicksMsec();
        while (!ready())
        {
            if (Time.GetTicksMsec() - start >= TimeoutMilliseconds) throw new TimeoutException(failure);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }
}
