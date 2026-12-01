using Godot;
using System;
using Watcher.Domain.Acoustics;

// Declared from the wearer's left to right; screen order and pointer cells follow this order.
public enum ChestHook { Left, MiddleLeft, MiddleRight, Right }
internal enum HookOperation { Empty, Busy, NoFit, Take, Hang, Exchange }

internal static class ChestHooks
{
    internal static readonly ChestHook[] All = Enum.GetValues<ChestHook>();
    internal static int Count => All.Length;
}

public partial class KeeperHands
{
    // One entry per ChestHook in declaration order. Missing or null entries leave that hook empty.
    [Export] public Godot.Collections.Array<PackedScene> InitialHookItems { get; set; } = [];
    private readonly ChestHookHardware[] _hooks = new ChestHookHardware[ChestHooks.Count];
    private readonly HandheldItem[] _hookItems = new HandheldItem[ChestHooks.Count];
    private Node3D _hookRack;
    private AudioStreamPlayer3D _hookSnap;
    private ImmersionAudio _audio;

    internal void BindAudio(ImmersionAudio audio)
    {
        _audio = audio;
        _hookSnap.Bus = audio.LocalBus;
    }

    private void BindChestHooks()
    {
        _hookRack = GetNode<Node3D>("../ChestMount/Hooks");
        _hookSnap = _hookRack.GetNode<AudioStreamPlayer3D>("Snap");
        foreach (var hook in ChestHooks.All)
            _hooks[(int)hook] = _hookRack.GetNode<ChestHookHardware>(hook.ToString());
        if (InitialHookItems.Count > ChestHooks.Count)
            throw new InvalidOperationException($"{InitialHookItems.Count} initial hook items for {ChestHooks.Count} hooks.");
        for (int i = 0; i < InitialHookItems.Count; i++)
            if (InitialHookItems[i] is { } scene) HangInitial((ChestHook)i, scene);
    }

    private void HangInitial(ChestHook hook, PackedScene scene)
    {
        var item = scene.Instantiate<HandheldItem>();
        item.Prepare(KeeperHand.Left);
        if (item.HookGrip == null) throw new InvalidOperationException($"Initial {hook} chest item needs a HookGrip.");
        HangItem(hook, item, false);
    }

    // The rack frame sits on the sternum. Reach paths are authored in this frame so they do not depend on one hook.
    internal Node3D HookRack => _hookRack;
    internal Node3D HookMount(ChestHook hook) => _hooks[(int)hook];
    internal HandheldItem OnHook(ChestHook hook) => _hookItems[(int)hook];
    internal Transform3D PalmTransform(KeeperHand hand) => _slots[Slot(hand)].Socket.GetGlobalTransformInterpolated();

    internal HookOperation Operation(KeeperHand hand, ChestHook hook)
    {
        var slot = _slots[Slot(hand)];
        if (!slot.ReadyForTransfer) return HookOperation.Busy;
        var hung = OnHook(hook);
        if (slot.Held != null && slot.Held.Item.HookGrip == null) return HookOperation.NoFit;
        if (hung == null) return slot.Held == null ? HookOperation.Empty : HookOperation.Hang;
        if (!hung.HasGrip(hand) || !TrySelectHolster(hand, hung, slot.Stowed, out _)) return HookOperation.NoFit;
        return slot.Held == null ? HookOperation.Take : HookOperation.Exchange;
    }

    internal KeeperHandContact HookContact(KeeperHand hand, ChestHook hook)
    {
        var mount = HookMount(hook).GetGlobalTransformInterpolated();
        var item = GetHeld(hand) ?? OnHook(hook);
        if (item?.HookGrip != null && item.HasGrip(hand))
        {
            var grip = item.Grip(hand);
            float side = hand == KeeperHand.Left ? -1 : 1;
            var workingAngle = mount.Basis * Basis.FromEuler(new(Mathf.DegToRad(item.Profile.HookPitchDegrees), side*.78f, side*.08f));
            // Thread a held item's loop from the side. To pick up a hanging item, reach for its actual grip.
            var point = GetHeld(hand) == null ? (mount * item.HookGrip.Transform.AffineInverse() * grip).Origin
                : mount.Origin + workingAngle * (grip.Origin - item.HookGrip.Position);
            var palm = new Transform3D(workingAngle * grip.Basis, point);
            return new(palm, item.Profile.Grip, item.Profile.GripRadius, 0);
        }
        var wrist = KeeperArmSolver.SurfaceBasis(hand, Vector3.Forward, Vector3.Up);
        return new(mount * new Transform3D(wrist, new Vector3(0, .025f, -.018f)), KeeperGrip.Pinch, .009f, 0);
    }

    internal void TransferAtHook(KeeperHand hand, ChestHook hook)
    {
        if (Operation(hand, hook) is not (HookOperation.Hang or HookOperation.Take or HookOperation.Exchange))
            throw new InvalidOperationException($"Cannot transfer {hand} at {hook}.");
        var slot = _slots[Slot(hand)];
        var incoming = OnHook(hook);
        var outgoing = slot.Held?.Item;
        StopUsing(slot);
        _hookItems[(int)hook] = null;
        slot.Held = null;
        if (outgoing != null) HangItem(hook, outgoing, true);
        Receive(hand, incoming);
        PlayHookSnap(hook);
    }

    // Whether an empty, idle hand can accept a loose item that was not carried before.
    internal bool CanTakeIntoHand(KeeperHand hand, HandheldItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var slot = _slots[Slot(hand)];
        if (!slot.ReadyForTransfer || slot.Held != null || item.IsQueuedForDeletion()) return false;
        item.BindMarkers();
        return item.HasGrip(hand) && TrySelectHolster(hand, item, slot.Stowed, out _);
    }

    // Moves a world item into an empty hand. Quick-draw gear on its mount is parked as a hook pickup would park it.
    internal void TakeIntoHand(KeeperHand hand, HandheldItem item)
    {
        if (!CanTakeIntoHand(hand, item)) throw new InvalidOperationException($"{hand} cannot take {item.DisplayLabel}.");
        if (item.GetParent() == null) throw new ArgumentException("Take an item placed in the world.", nameof(item));
        item.Immerse(_immersed);
        Receive(hand, item);
    }

    private void Receive(KeeperHand hand, HandheldItem incoming)
    {
        var slot = _slots[Slot(hand)];
        Carry carry = null;
        if (incoming != null)
        {
            if (!TrySelectHolster(hand, incoming, slot.Stowed, out var holster))
                throw new InvalidOperationException($"No equipment mount can receive {incoming.DisplayLabel}.");
            carry = new(incoming, holster);
        }
        if (slot.Stowed && slot.Assigned != null) slot.Parked.Push(slot.Assigned);
        slot.Assigned = carry;
        slot.Stowed = false;
        if (carry != null) Mount(carry, slot, hand, true);
        else RestoreParked(slot);
    }

    private void PlayHookSnap(ChestHook hook)
    {
        _hookSnap.Position = HookMount(hook).Position;
        if (_audio == null) _hookSnap.Play();
        else
        {
            _hookSnap.Bus = _audio.NearBus;
            _audio.Voices.Play(_hookSnap, AcousticVoiceClass.Focus);
        }
    }

    private static void RestoreParked(SlotState slot)
    {
        if (!slot.Parked.TryPop(out var parked)) return;
        slot.Assigned = parked;
        slot.Stowed = true;
    }

    internal ChestHook? FirstEmptyHook()
    {
        foreach (var hook in ChestHooks.All)
            if (OnHook(hook) == null) return hook;
        return null;
    }

    // Hangs a loose world item straight onto an empty hook, e.g. salvage taken from a locker while both hands are full.
    internal void HangFromWorld(ChestHook hook, HandheldItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (OnHook(hook) != null) throw new InvalidOperationException($"{hook} already carries {OnHook(hook).DisplayLabel}.");
        if (item.GetParent() == null) throw new ArgumentException("Hang an item placed in the world.", nameof(item));
        item.BindMarkers();
        if (item.HookGrip == null) throw new InvalidOperationException($"{item.DisplayLabel} has no HookGrip.");
        item.Immerse(_immersed);
        HangItem(hook, item, true);
        PlayHookSnap(hook);
    }

    // Like Unequip, the caller owns the returned instance.
    internal HandheldItem Unhook(ChestHook hook)
    {
        var item = OnHook(hook);
        if (item == null) return null;
        foreach (var slot in _slots)
            if (slot.Held?.Item == item || slot.Transfer?.Item == item)
                throw new InvalidOperationException($"{item.DisplayLabel} on {hook} is still in a hand transfer.");
        _hookItems[(int)hook] = null;
        return DetachItem(item);
    }

    private void HangItem(ChestHook hook, HandheldItem item, bool moving)
    {
        item.Use(false);
        Attach(item, HookMount(hook), moving);
        item.Dress(item.HookGrip.Transform.AffineInverse(), moving, item.HookGrip);
        _hookItems[(int)hook] = item;
    }

    internal void HoldGateOpen(ChestHook? open)
    {
        foreach (var hook in ChestHooks.All) _hooks[(int)hook].HoldOpen(hook == open);
    }

    internal float GateAngle(ChestHook hook) => _hooks[(int)hook].GateAngle;
    internal float WebbingSway(ChestHook hook) => _hooks[(int)hook].WebbingSway;
}
