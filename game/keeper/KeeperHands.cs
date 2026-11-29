using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class KeeperHands : Node
{
    [Export] public PackedScene InitialLeftItem { get; set; }
    [Export] public PackedScene InitialRightItem { get; set; }

    private sealed record Carry(HandheldItem Item, Node3D Holster);
    private enum Passage { ToHolster, FromHolster }
    private sealed class SlotState
    {
        public Node3D Socket;
        public Carry Assigned, Held, Transfer;
        // A visibly empty hand can borrow from a hook while its quick-draw gear stays on its original mount.
        public readonly Stack<Carry> Parked = new();
        public readonly KeeperRadioPlayback Radio = new();
        public Passage Passage;
        public float Progress;
        public bool Withdrawing, Stowed, Reserved;
        public Carry Wanted => Stowed || Reserved ? null : Assigned;
    }

    private const float ReachSeconds = .19f, SeatingTolerance = .025f;
    private readonly SlotState[] _slots = [new(), new()];
    private readonly Node3D[,] _holsters = new Node3D[2,2];
    private bool _immersed;

    public override void _Ready()
    {
        var rig = GetNode<Skeleton3D>("../Model/Skeleton3D");
        _slots[0].Socket = MakeSocket(rig, KeeperHand.Left, "HandL");
        _slots[1].Socket = MakeSocket(rig, KeeperHand.Right, "HandR");
        _holsters[(int)KeeperHolster.Chest,0] = GetNode<Node3D>("../ChestMount/ChestLHolster");
        _holsters[(int)KeeperHolster.Chest,1] = GetNode<Node3D>("../ChestMount/ChestRHolster");
        _holsters[(int)KeeperHolster.Belt,0] = GetNode<Node3D>("../BeltMount/BeltLHolster");
        _holsters[(int)KeeperHolster.Belt,1] = GetNode<Node3D>("../BeltMount/BeltRHolster");
        BindChestHooks();
        if (InitialLeftItem != null) Equip(KeeperHand.Left, InitialLeftItem.Instantiate<HandheldItem>());
        if (InitialRightItem != null) Equip(KeeperHand.Right, InitialRightItem.Instantiate<HandheldItem>());
    }

    private static Node3D MakeSocket(Skeleton3D rig, KeeperHand hand, string bone)
    {
        if (rig.FindBone(bone) < 0) throw new InvalidOperationException($"Missing hand bone {bone}.");
        var attachment = new BoneAttachment3D { Name = bone + "Attachment", BoneName = bone };
        rig.AddChild(attachment);
        var socket = new Node3D { Name = "Grip", Position = KeeperArmSolver.SocketOffset(hand) };
        attachment.AddChild(socket);
        return socket;
    }

    internal static int Slot(KeeperHand hand) => hand switch
    {
        KeeperHand.Left => 0,
        KeeperHand.Right => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(hand))
    };

    public HandheldItem GetEquipped(KeeperHand hand) => _slots[Slot(hand)].Assigned?.Item;
    public HandheldItem GetHeld(KeeperHand hand) => _slots[Slot(hand)].Held?.Item;
    internal void SetGripOffset(KeeperHand hand, Vector3 offset)
    {
        var socket = _slots[Slot(hand)].Socket;
        if (socket.Position != offset) socket.Position = offset;
    }
    public bool IsStowed(KeeperHand hand) => _slots[Slot(hand)].Stowed;

    // An inventory owns every instance returned by Equip or Unequip, including a mid-transfer removal.
    public HandheldItem Equip(KeeperHand hand, HandheldItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        int i = Slot(hand);
        var slot = _slots[i];
        if (slot.Socket == null) throw new InvalidOperationException("Hand sockets are not ready.");
        if (item.GetParent() != null || item.IsQueuedForDeletion())
            throw new ArgumentException("Equip a live item with no parent.", nameof(item));
        item.Prepare(hand);
        var storage = SelectHolster(i, item.Profile.Holster) ?? throw new InvalidOperationException("Both equipment mounts are occupied.");
        var previous = Unequip(hand);
        var carry = new Carry(item, storage);
        slot.Assigned = carry;
        item.Immerse(_immersed);
        if (slot.Held == null && slot.Wanted == carry && slot.Transfer == null)
            Mount(carry, slot, hand, false);
        else Park(carry, false);
        return previous;
    }

    private Node3D SelectHolster(int hand, KeeperHolster style, bool keepCurrent = false)
    {
        for (int offset = 0; offset < 2; offset++)
        {
            var mount = _holsters[(int)style,(hand + offset) % 2];
            if (_slots[1-hand].Assigned?.Holster == mount || (keepCurrent && _slots[hand].Assigned?.Holster == mount)) continue;
            if (!IsParkedAt(_slots[0], mount) && !IsParkedAt(_slots[1], mount)) return mount;
        }
        return null;
    }

    private static bool IsParkedAt(SlotState slot, Node3D mount)
    {
        foreach (var parked in slot.Parked) if (parked.Holster == mount) return true;
        return false;
    }

    public HandheldItem Unequip(KeeperHand hand)
    {
        var slot = _slots[Slot(hand)];
        var carry = slot.Assigned;
        if (carry == null) return null;
        slot.Assigned = null;
        foreach (var state in _slots)
        {
            if (state.Transfer == carry) state.Transfer = null;
            if (state.Held == carry) state.Held = null;
        }
        var item = carry.Item;
        item.Use(false);
        item.Immerse(false);
        item.GetParent().RemoveChild(item);
        item.Transform = Transform3D.Identity;
        return item;
    }

    public void SwapHands()
    {
        // Validate both fits before publishing either new logical owner.
        _slots[0].Assigned?.Item.Grip(KeeperHand.Right);
        _slots[1].Assigned?.Item.Grip(KeeperHand.Left);
        foreach (var state in _slots) state.Held?.Item.Use(false);
        (_slots[0].Assigned, _slots[1].Assigned) = (_slots[1].Assigned, _slots[0].Assigned);
    }

    public void ToggleStowed(KeeperHand hand)
    {
        var slot = _slots[Slot(hand)];
        if (slot.Assigned == null) RestoreParked(slot);
        if (slot.Assigned == null) return;
        slot.Stowed = !slot.Stowed;
        if (slot.Stowed) slot.Held?.Item.Use(false);
    }

    public void SetUsing(KeeperHand hand, bool pressed)
    {
        var slot = _slots[Slot(hand)];
        bool use = pressed && slot.Wanted == slot.Held;
        if (slot.Held?.Item is MarineRadioItem radio)
        {
            slot.Radio.Request(radio, use);
            return;
        }
        if (!pressed) slot.Radio.Request(null, false);
        // Once the hand has picked the tool up, its controls are usable during the lift.
        slot.Held?.Item.Use(use, hand);
    }

    internal KeeperRadioPose PresentRadio(KeeperHand hand, bool animate, bool ready, float delta)
    {
        var slot = _slots[Slot(hand)];
        var radio = slot.Wanted == slot.Held ? slot.Held?.Item as MarineRadioItem : null;
        bool transmitting = radio?.IsUsing == true;
        var pose = slot.Radio.Advance(radio, hand, animate, ready, delta);
        if (!transmitting && radio?.IsUsing == true) _audio?.PlayRadioSample(radio);
        return pose;
    }

    public void SetImmersed(bool immersed)
    {
        if (_immersed == immersed) return;
        _immersed = immersed;
        foreach (var slot in _slots) slot.Assigned?.Item.Immerse(immersed);
        foreach (var slot in _slots)
            foreach (var parked in slot.Parked) parked.Item.Immerse(immersed);
        foreach (var item in _hookItems) item?.Immerse(immersed);
    }

    internal void StepCarry(float delta, bool leftReserved, bool rightReserved)
    {
        _slots[0].Reserved = leftReserved;
        _slots[1].Reserved = rightReserved;
        AdvanceTransfer(KeeperHand.Left, _slots[0], delta);
        AdvanceTransfer(KeeperHand.Right, _slots[1], delta);
    }

    private static void AdvanceTransfer(KeeperHand hand, SlotState slot, float delta)
    {
        if (slot.Transfer == null) BeginTransfer(slot);
        if (slot.Transfer == null) return;
        bool depositing = slot.Passage == Passage.ToHolster;
        if (depositing == (slot.Wanted == slot.Transfer)) slot.Withdrawing = true;
        if (!slot.Withdrawing && slot.Progress == 1 && PalmAtDock(hand,slot))
        {
            if (depositing)
            {
                Park(slot.Transfer, true);
                slot.Held = null;
            }
            else Mount(slot.Transfer, slot, hand, true);
            slot.Withdrawing = true;
        }
        slot.Progress = Mathf.MoveToward(slot.Progress, slot.Withdrawing ? 0 : 1, delta / ReachSeconds);
        if (slot.Withdrawing && slot.Progress == 0) slot.Transfer = null;
    }

    private static void BeginTransfer(SlotState slot)
    {
        if (slot.Held == slot.Wanted) return;
        if (slot.Held != null)
        {
            slot.Transfer = slot.Held;
            slot.Passage = Passage.ToHolster;
            slot.Held.Item.Use(false);
        }
        else if (slot.Wanted != null && slot.Wanted.Item.GetParent() == slot.Wanted.Holster)
        {
            slot.Transfer = slot.Wanted;
            slot.Passage = Passage.FromHolster;
        }
        slot.Progress = 0;
        slot.Withdrawing = false;
    }

    private static Transform3D DockPose(Carry item, KeeperHand hand) =>
        item.Holster.GetGlobalTransformInterpolated() * item.Item.StorageFit * item.Item.Grip(hand);

    private static bool PalmAtDock(KeeperHand hand, SlotState slot)
    {
        var target = DockPose(slot.Transfer, hand);
        return slot.Socket.GetGlobalTransformInterpolated().Origin.DistanceSquaredTo(target.Origin)
            <= SeatingTolerance * SeatingTolerance;
    }

    internal bool TryGetTransfer(KeeperHand hand, out Transform3D worldPalm, out float weight)
    {
        var slot = _slots[Slot(hand)];
        weight = Mathf.SmoothStep(0, 1, slot.Progress);
        worldPalm = Transform3D.Identity;
        if (slot.Transfer == null) return false;
        worldPalm = DockPose(slot.Transfer, hand);
        // The offset is applied before the caller's Hermite blend, so it vanishes at both endpoints.
        var hook = slot.Transfer.Holster.GetGlobalTransformInterpolated().Basis;
        worldPalm.Origin += (hook.Y * .08f - hook.Z * .16f) * (1 - weight);
        return true;
    }

    private static void Park(Carry carry, bool moving)
    {
        Attach(carry.Item, carry.Holster, moving);
        carry.Item.Dress(carry.Item.StorageFit, moving);
    }

    private static void Mount(Carry carry, SlotState slot, KeeperHand hand, bool moving)
    {
        Attach(carry.Item, slot.Socket, moving);
        carry.Item.Dress(carry.Item.Grip(hand).AffineInverse(), moving);
        slot.Held = carry;
    }

    private static void Attach(HandheldItem item, Node3D parent, bool moving)
    {
        if (moving) item.Reparent(parent, true);
        else parent.AddChild(item);
    }

    internal void AdvanceDynamics(Vector3 worldAcceleration, Vector3 worldWind, float delta) =>
        AdvanceDynamics(worldAcceleration, worldAcceleration, worldWind, delta);

    internal void AdvanceDynamics(Vector3 leftAcceleration, Vector3 rightAcceleration, Vector3 worldWind, float delta,
        Basis? leftBasis = null, Basis? rightBasis = null)
    {
        foreach (var item in _hookItems) item?.AdvanceDocked(delta);
        for (int i = 0; i < _slots.Length; i++)
        {
            var slot = _slots[i];
            if (slot.Assigned != null && slot.Assigned.Item.GetParent() == slot.Assigned.Holster)
                slot.Assigned.Item.AdvanceDocked(delta);
            if (slot.Held == null) continue;
            float swingWeight = slot.Transfer == null ? 1 : 1 - Mathf.SmoothStep(0, 1, slot.Progress);
            var basis = (i == 0 ? leftBasis : rightBasis) ?? slot.Socket.GetGlobalTransformInterpolated().Basis;
            slot.Held.Item.Advance(basis.Orthonormalized(),
                i == 0 ? leftAcceleration : rightAcceleration, worldWind, swingWeight, delta);
        }
    }

    internal KeeperPalmPose SeatAnimatedGrip(KeeperHand hand, KeeperPalmPose pose)
    {
        var item = GetHeld(hand);
        if (pose.Source != KeeperHandPoseSource.Carry || item == null) return pose;
        if (!pose.FollowHeldSwing)
            return pose with { Press = item.IsUsing ? item.ThumbPress : 0 };
        // Keep the integral bail in the hand while the wrist follows the lantern's pendulum.
        var grip = item.Grip(hand);
        var palm = pose.Palm;
        palm.Basis *= (item.Transform * grip).Basis;
        item.Transform = grip.AffineInverse();
        return pose with { Palm = palm };
    }
}
