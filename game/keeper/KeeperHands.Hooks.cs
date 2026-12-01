using Godot;
using System;
using Watcher.Domain.Acoustics;

internal enum ChestHook { Left, Middle, Right }
internal enum HookOperation { Empty, Busy, NoFit, Take, Hang, Exchange }

public partial class KeeperHands
{
    [Export] public PackedScene InitialHookItem { get; set; }
    private readonly Node3D[] _hooks = new Node3D[3], _gates = new Node3D[3];
    private readonly HandheldItem[] _hookItems = new HandheldItem[3];
    private AudioStreamPlayer3D _hookSnap;
    private ImmersionAudio _audio;

    internal void BindAudio(ImmersionAudio audio)
    {
        _audio = audio;
        _hookSnap.Bus = audio.LocalBus;
    }

    private void BindChestHooks()
    {
        _hookSnap = GetNode<AudioStreamPlayer3D>("../ChestMount/Hooks/Snap");
        foreach (var hook in Enum.GetValues<ChestHook>())
        {
            var mount = GetNode<Node3D>($"../ChestMount/Hooks/{hook}");
            _hooks[(int)hook] = mount;
            _gates[(int)hook] = mount.GetNode<Node3D>("Hardware/Hinge");
        }
        if (InitialHookItem == null) return;
        var item = InitialHookItem.Instantiate<HandheldItem>();
        item.Prepare(KeeperHand.Left);
        if (item.HookGrip == null) throw new InvalidOperationException("Initial chest item needs a HookGrip.");
        HangItem(ChestHook.Left, item, false);
    }

    internal Node3D HookMount(ChestHook hook) => _hooks[(int)hook];
    internal HandheldItem OnHook(ChestHook hook) => _hookItems[(int)hook];
    internal Transform3D PalmTransform(KeeperHand hand) => _slots[Slot(hand)].Socket.GetGlobalTransformInterpolated();

    internal HookOperation Operation(KeeperHand hand, ChestHook hook)
    {
        int i = Slot(hand);
        var slot = _slots[i];
        if (slot.Transfer != null || slot.Reserved || slot.Held != slot.Wanted) return HookOperation.Busy;
        var hung = OnHook(hook);
        if (slot.Held != null && slot.Held.Item.HookGrip == null) return HookOperation.NoFit;
        if (hung == null) return slot.Held == null ? HookOperation.Empty : HookOperation.Hang;
        if (!hung.HasGrip(hand) || SelectHolster(i, hung.Profile.Holster, slot.Stowed) == null) return HookOperation.NoFit;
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
        int i = Slot(hand);
        var slot = _slots[i];
        var incoming = OnHook(hook);
        var outgoing = slot.Held?.Item;
        var carry = incoming == null ? null : new Carry(incoming, SelectHolster(i, incoming.Profile.Holster, slot.Stowed));
        if (slot.Stowed && slot.Assigned != null) slot.Parked.Push(slot.Assigned);
        _hookItems[(int)hook] = null;
        slot.Held = null;
        slot.Assigned = carry;
        slot.Stowed = false;
        if (outgoing != null) HangItem(hook, outgoing, true);
        if (carry != null) Mount(carry, slot, hand, true);
        else RestoreParked(slot);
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

    private void HangItem(ChestHook hook, HandheldItem item, bool moving)
    {
        item.Use(false);
        Attach(item, HookMount(hook), moving);
        item.Dress(item.HookGrip.Transform.AffineInverse(), moving, item.HookGrip);
        _hookItems[(int)hook] = item;
    }

    internal void AnimateGates(ChestHook? open, float delta)
    {
        for (int i = 0; i < _gates.Length; i++)
        {
            var gate = _gates[i];
            float angle = Mathf.MoveToward(gate.Rotation.Z, (ChestHook)i == open ? .65f : 0, 6f * delta);
            if (angle != gate.Rotation.Z) gate.Rotation = new(0, 0, angle);
        }
    }
}
