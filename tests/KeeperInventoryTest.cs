using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperInventoryTest : AsyncSceneTest
{
    private const KeeperHand Left = KeeperHand.Left, Right = KeeperHand.Right;
    private const float Step = 1f / 60;
    private readonly Dictionary<KeeperItemId, HandheldItem> _items = new();
    private PatrolPlayer _player;
    private KeeperHands Hands => _player.Hands;

    protected override Task RunTest()
    {
        _player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        _player.ProcessMode = Node.ProcessModeEnum.Disabled;
        Root.AddChild(_player);
        try
        {
            foreach (var item in Hands.OwnedKeeperItems()) _items.Add(item.VoyageItemId.Value, item);
            CheckReservationStopsOnlyOneHand();
            LoadOccupiedHolsters();
            CheckTemporaryCarry();
            CheckHookAndRelease();
            CheckMarlinspikeReturn();
        }
        finally
        {
            _player.Free();
            foreach (var item in _items.Values)
                if (GodotObject.IsInstanceValid(item)) item.Free();
        }
        GD.Print("Keeper inventory passed one-hand yield, no-holster salvage, hook regrasp, save restore, and marlinspike return.");
        Quit();
        return Task.CompletedTask;
    }

    private void CheckReservationStopsOnlyOneHand()
    {
        var radio = _items[KeeperItemId.MarineRadio];
        var lamp = (HurricaneLanternItem)_items[KeeperItemId.Lantern];
        lamp.RestoreLit(false);
        Hands.SetUsing(Right, true);
        Hands.SetUsing(Left, true);
        Hands.PresentRadio(Left, animate: false, ready: true, delta: Step);
        Require(lamp.Lit && lamp.IsUsing && radio.IsUsing, "Both tools must be active before the right hand yields.");
        uint serial = lamp.UseSerial;
        Hands.StepCarry(Step, leftReserved: false, rightReserved: true);
        Require(radio.IsUsing && !lamp.IsUsing && !lamp.Lit && !lamp.GetNode<Light3D>("Wick").Visible,
            "A right-hand reservation failed to extinguish the real wick or interrupted the left radio.");
        Hands.StepCarry(Step, leftReserved: false, rightReserved: false);
        Require(!lamp.Lit && lamp.UseSerial == serial, "Releasing a reservation relit the lamp or faked a use press.");
    }

    private void LoadOccupiedHolsters()
    {
        Hands.DetachKeeperItemsForRestore();
        Hands.RestoreKeeperItems(
        [
            new(KeeperItemId.MarineRadio, KeeperItemLocation.Parked, Left, Left, ParkedOrder: 0),
            new(KeeperItemId.Lantern, KeeperItemLocation.Stowed, Left, Right, Lit: false),
            new(KeeperItemId.Marlinspike, KeeperItemLocation.Held, Right, Right),
            new(KeeperItemId.Keys, KeeperItemLocation.Hook, Hook: ChestHook.Left),
            new(KeeperItemId.Telescope, KeeperItemLocation.Hook, Hook: ChestHook.MiddleLeft, Filter: TelescopeFilter.Polarized),
            new(KeeperItemId.Compass, KeeperItemLocation.Hook, Hook: ChestHook.Right),
        ], _items);
        var salvage = GD.Load<PackedScene>("res://game/keeper/items/salvage/biscuit_tin.tscn").Instantiate<HandheldItem>();
        salvage.Name = "RenamedBiscuitTin";
        Root.AddChild(salvage);
        _items.Add(KeeperItemId.BiscuitTin, salvage);
        Require(salvage.VoyageItemId == KeeperItemId.BiscuitTin && salvage.CanDropAsSalvage,
            "Renaming a salvage instance changed its persistent ID.");
        Require(Hands.CanTakeIntoHand(Left, salvage), "Occupied chest mounts blocked a genuinely empty hand.");
        Hands.TakeIntoHand(Left, salvage);
    }

    private void CheckTemporaryCarry()
    {
        var salvage = _items[KeeperItemId.BiscuitTin];
        var spike = _items[KeeperItemId.Marlinspike];
        Hands.StepCarry(Step, leftReserved: true, rightReserved: false);
        Require(Hands.GetHeld(Left) == null && Hands.GetEquipped(Left) == salvage && !salvage.IsVisibleInTree(),
            "A no-holster item stayed in the required hand or was lost.");
        Require(Hands.GetHeld(Right) == spike, "Yielding the left hand disturbed the right-hand item.");
        var entries = Hands.CaptureKeeperItems().ToArray();
        var storage = entries.Single(item => item.Id == KeeperItemId.BiscuitTin);
        Require(storage.Location == KeeperItemLocation.Suspended && storage.Hand == Left && storage.HolsterSide == null,
            "Suspended salvage did not remember its original hand.");
        Hands.DetachKeeperItemsForRestore();
        Require(_items.Values.All(item => item.GetParent() == null), "Inventory restore left old scene ownership behind.");
        Hands.RestoreKeeperItems(entries, _items);
        Require(Hands.CaptureKeeperItems().SequenceEqual(entries) && Hands.OwnedKeeperItems().Distinct().Count() == _items.Count,
            "Round-tripping gear changed hook, mount, item settings, or parked stack ownership.");
        Hands.StepCarry(Step, leftReserved: false, rightReserved: false);
        Require(Hands.GetHeld(Left) == salvage && salvage.IsVisibleInTree() && Hands.GetHeld(Right) == spike,
            "Available hands did not regain the same salvage instance.");
    }

    private void CheckHookAndRelease()
    {
        const ChestHook hook = ChestHook.MiddleRight;
        var salvage = _items[KeeperItemId.BiscuitTin];
        var lamp = _items[KeeperItemId.Lantern];
        Require(Hands.Operation(Left, hook) == HookOperation.Hang, "Temporary salvage could not hang on its chest hook.");
        Hands.TransferAtHook(Left, hook);
        Require(Hands.GetEquipped(Left) == lamp && Hands.IsStowed(Left), "Hanging salvage lost the most recently parked gear.");
        Require(Hands.Operation(Left, hook) == HookOperation.Take, "Empty hand could not retrieve salvage from a hook.");
        var mount = Hands.HookMount(hook);
        var fit = salvage.Transform;
        Hands.TransferAtHook(Left, hook);
        Hands.HoldHookPickup(Left, mount, fit);
        Hands.SetUsing(Left, true);
        Require(!salvage.IsUsing && !Hands.CanReleaseSalvage(Left, salvage), "Regrasp admitted use or relinquished an unseated item.");
        Hands.SeatHookPickup(Left);
        Require(Hands.ReleaseSalvage(Left, salvage) == salvage && salvage.GetParent() == null,
            "Releasing held salvage did not return its detached instance.");
        Require(Hands.GetEquipped(Left) == lamp && Hands.IsStowed(Left) && Hands.GetHeld(Left) == null,
            "Salvage release failed to restore parked gear to the original hand.");
    }

    private void CheckMarlinspikeReturn()
    {
        var spike = (MarlinspikeItem)_items[KeeperItemId.Marlinspike];
        var wedge = new Node3D();
        Root.AddChild(wedge);
        try
        {
            Hands.LoanMarlinspike(Right, spike, wedge);
            var saved = Hands.CaptureKeeperItems().Single(item => item.Id == KeeperItemId.Marlinspike);
            Require(Hands.GetHeld(Right) == null && spike.GetParent() == wedge && saved.Hand == Right &&
                saved.Location == KeeperItemLocation.Held && saved.HolsterSide == Right, "The box loan lost the spike's stable owner.");
            Hands.StepCarry(Step, leftReserved: false, rightReserved: true);
            Root.RemoveChild(wedge);
            Hands.ReturnMarlinspike(Right, spike);
            var holster = _player.GetNode<Node3D>("Keeper/ChestMount/ChestRHolster");
            Require(Hands.GetHeld(Right) == null && Hands.GetEquipped(Right) == spike && spike.GetParent() == holster,
                "Returning from a removed box while busy did not preserve the original holster.");
        }
        finally { wedge.Free(); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
