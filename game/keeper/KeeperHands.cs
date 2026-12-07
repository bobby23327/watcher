using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class KeeperHands : Node
{
    [Export] public PackedScene InitialLeftItem { get; set; }
    [Export] public PackedScene InitialRightItem { get; set; }

    private sealed record Carry(HandheldItem Item, Node3D Holster);
    private sealed record HookPickup(Node3D Mount, Transform3D Fit, bool PreviousTopLevel);
    private enum Passage { ToHolster, FromHolster }
    private enum TransferPhase { Approaching, Seated, Withdrawing }
    private sealed class SlotState
    {
        public Node3D Socket;
        public Carry Assigned, Held, Transfer;
        // A visibly empty hand can borrow from a hook while its quick-draw gear stays on its original mount.
        public readonly Stack<Carry> Parked = new();
        public readonly KeeperRadioPlayback Radio = new();
        public HookPickup Pickup;
        public Node3D LoanMount;
        public Passage Passage;
        public TransferPhase Phase;
        public Transform3D TransferStart;
        public float Progress, StartingShape;
        public bool Stowed, Reserved;
        public Carry Wanted => Stowed || Reserved || LoanMount != null ? null : Assigned;
        public bool ReadyForTransfer => !Reserved && Transfer == null && Pickup == null && LoanMount == null && Held == Wanted;
        public bool CanUseHeldItem => Held != null && Pickup == null && Held == Wanted;
    }

    private const float StowSeconds = .34f, DrawSeconds = .30f, DockSeconds = .055f, ClearSeconds = .24f;
    private const float YieldStowSeconds = .28f, YieldClearSeconds = .17f;
    private const float SeatingTolerance = .025f;
    private readonly SlotState[] _slots = [new(), new()];
    private readonly Node3D[,] _holsters = new Node3D[2,2];
    private Node3D _suspendedMount;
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
        _suspendedMount = new Node3D { Name = "SuspendedCarry", Visible = false };
        AddChild(_suspendedMount);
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

    internal static readonly KeeperHand[] All = [KeeperHand.Left, KeeperHand.Right];

    internal static int Slot(KeeperHand hand) => hand switch
    {
        KeeperHand.Left => 0,
        KeeperHand.Right => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(hand))
    };

    public HandheldItem GetEquipped(KeeperHand hand) => _slots[Slot(hand)].Assigned?.Item;
    public HandheldItem GetHeld(KeeperHand hand) => _slots[Slot(hand)].Held?.Item;
    internal HandheldItem GetUsableHeld(KeeperHand hand) => _slots[Slot(hand)].CanUseHeldItem ? _slots[Slot(hand)].Held.Item : null;

    internal HurricaneLanternItem FindActiveLantern(out KeeperHand? heldHand)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Held?.Item is HurricaneLanternItem held)
            {
                heldHand = i == 0 ? KeeperHand.Left : KeeperHand.Right;
                return held;
            }
        }
        heldHand = null;
        foreach (var item in _hookItems)
            if (item is HurricaneLanternItem hooked) return hooked;
        foreach (var slot in _slots)
        {
            if (MountedLantern(slot.Assigned) is { } assigned) return assigned;
            foreach (var carry in slot.Parked)
                if (MountedLantern(carry) is { } parked) return parked;
        }
        return null;
    }

    private static HurricaneLanternItem MountedLantern(Carry carry) =>
        carry is { Holster: not null, Item: HurricaneLanternItem lantern } && lantern.GetParent() == carry.Holster
            ? lantern : null;

    internal void SetGripOffset(KeeperHand hand, Vector3 offset)
    {
        var socket = _slots[Slot(hand)].Socket;
        if (socket.Position != offset) socket.Position = offset;
    }
    public bool IsStowed(KeeperHand hand) => _slots[Slot(hand)].Stowed;

    internal bool CanToggleStow(KeeperHand hand)
    {
        var slot = _slots[Slot(hand)];
        if (slot.LoanMount != null) return false;
        return slot.Assigned != null ? slot.Assigned.Holster != null : slot.Parked.Count > 0;
    }

    internal bool IsHandStowedOrParked(KeeperHand hand)
    {
        var slot = _slots[Slot(hand)];
        return slot.LoanMount == null && (slot.Assigned == null ? slot.Parked.Count > 0 : slot.Stowed && slot.Assigned.Holster != null);
    }

    // An inventory owns every instance returned by Equip or Unequip, including a mid-transfer removal.
    public HandheldItem Equip(KeeperHand hand, HandheldItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var slot = _slots[Slot(hand)];
        if (slot.Socket == null) throw new InvalidOperationException("Hand sockets are not ready.");
        if (item.GetParent() != null || item.IsQueuedForDeletion())
            throw new ArgumentException("Equip a live item with no parent.", nameof(item));
        item.Prepare(hand);
        if (!TrySelectHolster(hand, item, keepCurrent: false, out var storage))
            throw new InvalidOperationException("Both equipment mounts are occupied.");
        var previous = Unequip(hand);
        var carry = new Carry(item, storage);
        slot.Assigned = carry;
        if (storage == null) slot.Stowed = false;
        if (slot.Held == null && slot.Wanted == carry && slot.Transfer == null)
            Mount(carry, slot, hand, false);
        else Stash(carry, false);
        item.Immerse(_immersed);
        return previous;
    }

    private bool TrySelectHolster(KeeperHand hand, HandheldItem item, bool keepCurrent, out Node3D holster)
    {
        holster = SelectHolster(Slot(hand), item.Profile.Holster, keepCurrent);
        return holster != null || item.CanDropAsSalvage;
    }

    private Node3D SelectHolster(int hand, KeeperHolster style, bool keepCurrent)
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
        if (slot.LoanMount != null) throw new InvalidOperationException($"The {hand} hand's marlinspike is on loan.");
        var carry = slot.Assigned;
        if (carry == null) return null;
        slot.Assigned = null;
        foreach (var state in _slots)
        {
            if (state.Transfer == carry) state.Transfer = null;
            if (state.Held == carry)
            {
                StopUsing(state);
                if (state.Pickup is { } pickup) carry.Item.TopLevel = pickup.PreviousTopLevel;
                (state.Held, state.Pickup) = (null, null);
            }
        }
        return DetachItem(carry.Item);
    }

    public void SwapHands()
    {
        if (_slots[0].LoanMount != null || _slots[1].LoanMount != null) return;
        // Validate both fits before publishing either new logical owner.
        _slots[0].Assigned?.Item.Grip(KeeperHand.Right);
        _slots[1].Assigned?.Item.Grip(KeeperHand.Left);
        foreach (var slot in _slots) StopUsing(slot);
        (_slots[0].Assigned, _slots[1].Assigned) = (_slots[1].Assigned, _slots[0].Assigned);
        foreach (var slot in _slots)
            if (slot.Assigned is { Holster: null }) slot.Stowed = false;
    }

    public void ToggleStowed(KeeperHand hand)
    {
        var slot = _slots[Slot(hand)];
        if (slot.LoanMount != null) return;
        if (slot.Assigned == null) RestoreParked(slot);
        if (slot.Assigned?.Holster == null) return;
        slot.Stowed = !slot.Stowed;
        if (slot.Stowed) StopUsing(slot);
    }

    public void SetUsing(KeeperHand hand, bool pressed)
    {
        var slot = _slots[Slot(hand)];
        bool use = pressed && slot.CanUseHeldItem;
        if (slot.Held?.Item is MarineRadioItem radio)
        {
            slot.Radio.Request(radio, use);
            return;
        }
        if (!pressed) slot.Radio.Request(null, false);
        slot.Held?.Item.Use(use, hand);
    }

    private static void StopUsing(SlotState slot)
    {
        slot.Radio.Request(null, false);
        slot.Held?.Item.Use(false);
    }

    internal KeeperRadioPose PresentRadio(KeeperHand hand, bool animate, bool ready, float delta)
    {
        var slot = _slots[Slot(hand)];
        var radio = slot.CanUseHeldItem ? slot.Held.Item as MarineRadioItem : null;
        bool transmitting = radio?.IsUsing == true;
        var pose = slot.Radio.Advance(radio, hand, animate, ready, delta);
        if (!transmitting && radio?.IsUsing == true) _audio?.PlayRadioSample(radio);
        return pose;
    }

    public void SetImmersed(bool immersed)
    {
        if (_immersed == immersed) return;
        _immersed = immersed;
        foreach (var item in OwnedKeeperItems()) item.Immerse(immersed);
    }

    internal void StepCarry(float delta, bool leftReserved, bool rightReserved)
    {
        ReserveHand(KeeperHand.Left, leftReserved);
        ReserveHand(KeeperHand.Right, rightReserved);
        AdvanceCarry(KeeperHand.Left, delta);
        AdvanceCarry(KeeperHand.Right, delta);
    }

    private void ReserveHand(KeeperHand hand, bool reserved)
    {
        var slot = _slots[Slot(hand)];
        if (slot.Reserved == reserved) return;
        slot.Reserved = reserved;
        if (!reserved) return;
        SeatHookPickup(hand, moving: true);
        StopUsing(slot);
        if (slot.Held?.Item is HurricaneLanternItem { Lit: true } lantern) lantern.RestoreLit(false);
    }

    private void AdvanceCarry(KeeperHand hand, float delta)
    {
        var slot = _slots[Slot(hand)];
        if (slot.Transfer == null && slot.Pickup == null)
        {
            if (slot.Held is { Holster: null } held && held != slot.Wanted)
            {
                Stash(held, false);
                slot.Held = null;
            }
            if (slot.Held == null && slot.Wanted is { Holster: null } wanted && wanted.Item.GetParent() == _suspendedMount)
            {
                Mount(wanted, slot, hand, false);
                wanted.Item.ResetPhysicsInterpolation();
            }
        }
        AdvanceTransfer(hand, slot, delta);
    }

    private static void AdvanceTransfer(KeeperHand hand, SlotState slot, float delta)
    {
        if (slot.Pickup != null) return;
        if (slot.Transfer == null) BeginTransfer(slot);
        if (slot.Transfer == null) return;
        if (slot.Phase == TransferPhase.Withdrawing)
        {
            float clear = slot.Reserved ? YieldClearSeconds : ClearSeconds;
            slot.Progress = Mathf.MoveToward(slot.Progress, 1, delta / clear);
            if (slot.Progress == 1) slot.Transfer = null;
            return;
        }
        bool depositing = slot.Passage == Passage.ToHolster;
        if (depositing == (slot.Wanted == slot.Transfer)) BeginTransferPhase(slot, TransferPhase.Withdrawing);
        else if (slot.Phase == TransferPhase.Approaching) AdvanceDockApproach(slot, depositing, delta);
        else SeatTransfer(hand, slot, depositing, delta);
    }

    private static void AdvanceDockApproach(SlotState slot, bool depositing, float delta)
    {
        float duration = depositing ? (slot.Reserved ? YieldStowSeconds : StowSeconds) : DrawSeconds;
        slot.Progress = Mathf.MoveToward(slot.Progress, 1, delta / duration);
        if (slot.Progress == 1) BeginTransferPhase(slot, TransferPhase.Seated);
    }

    private static void SeatTransfer(KeeperHand hand, SlotState slot, bool depositing, float delta)
    {
        if (!PalmAtDock(hand, slot)) { slot.Progress = 0; return; }
        slot.Progress = Mathf.MoveToward(slot.Progress, 1, delta / DockSeconds);
        if (slot.Progress < 1) return;
        if (depositing)
        {
            Park(slot.Transfer, true);
            slot.Held = null;
        }
        else Mount(slot.Transfer, slot, hand, true);
        BeginTransferPhase(slot, TransferPhase.Withdrawing);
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
        else if (slot.Wanted is { Holster: not null } wanted && wanted.Item.GetParent() == wanted.Holster)
        {
            slot.Transfer = wanted;
            slot.Passage = Passage.FromHolster;
        }
        if (slot.Transfer != null) BeginTransferPhase(slot, TransferPhase.Approaching);
    }

    private static void BeginTransferPhase(SlotState slot, TransferPhase phase)
    {
        var holster = slot.Transfer.Holster.GetGlobalTransformInterpolated();
        slot.TransferStart = holster.AffineInverse() * slot.Socket.GetGlobalTransformInterpolated();
        slot.StartingShape = TransferGripShape(slot);
        (slot.Phase, slot.Progress) = (phase, 0);
    }

    private static Transform3D DockPose(SlotState slot, KeeperHand hand)
    {
        var carry = slot.Transfer;
        var item = slot.Passage == Passage.ToHolster ? carry.Holster.GetGlobalTransformInterpolated() * carry.Item.StorageFit
            : carry.Item.GetGlobalTransformInterpolated();
        return item * carry.Item.Grip(hand);
    }

    private static bool PalmAtDock(KeeperHand hand, SlotState slot)
    {
        var target = DockPose(slot, hand);
        return slot.Socket.GetGlobalTransformInterpolated().Origin.DistanceSquaredTo(target.Origin)
            <= SeatingTolerance * SeatingTolerance;
    }

    internal bool TryGetTransfer(KeeperHand hand, out Transform3D worldPalm, out float weight)
    {
        var pose = TransferPose(hand);
        worldPalm = pose?.WorldPalm ?? Transform3D.Identity;
        weight = pose?.Weight ?? 0;
        return pose.HasValue;
    }

    internal KeeperEquipmentPose? TransferPose(KeeperHand hand)
    {
        var slot = _slots[Slot(hand)];
        if (slot.Transfer == null) return null;
        var profile = slot.Transfer.Item.Profile;
        float progress = slot.Progress;
        var frame = slot.Transfer.Holster.GetGlobalTransformInterpolated();
        float side = hand == KeeperHand.Left ? -1 : 1;
        if (slot.Phase == TransferPhase.Withdrawing)
        {
            float shape = slot.Held != null ? 1 : slot.StartingShape * (1 - Mathf.SmoothStep(0, .65f, progress));
            var clear = KeeperEquipmentPath.Clear(slot.TransferStart, side, progress, .039f, .089f);
            return new(frame * clear, KeeperEquipmentPath.ReturnWeight(progress), profile.Grip, profile.GripRadius, shape);
        }
        var seat = DockPose(slot, hand);
        if (slot.Phase == TransferPhase.Seated) return new(seat, 1, profile.Grip, profile.GripRadius);
        var departure = new Vector3(side * .049f, .031f, -.075f);
        var entry = new Vector3(side * .026f, slot.Held != null ? .054f : -.019f, -.089f);
        var approach = KeeperEquipmentPath.Approach(slot.TransferStart, frame.AffineInverse() * seat,
            departure, entry, progress, side * .21f);
        return new(frame * approach, 1, profile.Grip, profile.GripRadius, TransferGripShape(slot));
    }

    private static float TransferGripShape(SlotState slot) =>
        slot.Held != null || slot.Phase == TransferPhase.Seated ? 1 : Mathf.SmoothStep(.50f, 1, slot.Progress);

    internal void HoldHookPickup(KeeperHand hand, Node3D mount, Transform3D fit)
    {
        var slot = _slots[Slot(hand)];
        if (!slot.ReadyForTransfer || slot.Held == null) throw new InvalidOperationException($"Cannot start a {hand} hook pickup.");
        var item = slot.Held.Item;
        // Bone IK runs after the item update. The moving socket must not pull the ring off the hook during regrasp.
        slot.Pickup = new(mount, fit, item.TopLevel);
        item.TopLevel = true;
        item.GlobalTransform = mount.GlobalTransform * fit;
        item.ResetPhysicsInterpolation();
    }

    internal KeeperHandContact? HookPickupContact(KeeperHand hand)
    {
        var slot = _slots[Slot(hand)];
        if (slot.Pickup is not { } pickup) return null;
        var item = slot.Held.Item;
        var palm = pickup.Mount.GetGlobalTransformInterpolated() * pickup.Fit * item.Grip(hand);
        return new(palm, item.Profile.Grip, item.Profile.GripRadius, 0);
    }

    internal void SeatHookPickup(KeeperHand hand, bool moving = false)
    {
        var slot = _slots[Slot(hand)];
        if (slot.Pickup is not { } pickup) return;
        var item = slot.Held.Item;
        var world = item.GlobalTransform;
        item.TopLevel = pickup.PreviousTopLevel;
        if (moving) item.GlobalTransform = world;
        item.Dress(item.Grip(hand).AffineInverse(), moving);
        item.ResetPhysicsInterpolation();
        slot.Pickup = null;
    }

    private static void Park(Carry carry, bool moving)
    {
        Attach(carry.Item, carry.Holster, moving);
        carry.Item.Dress(carry.Item.StorageFit, moving);
    }

    private void Stash(Carry carry, bool moving)
    {
        if (carry.Holster != null) Park(carry, moving);
        else
        {
            Attach(carry.Item, _suspendedMount, false);
            carry.Item.Dress(Transform3D.Identity, false);
        }
    }

    private static void Mount(Carry carry, SlotState slot, KeeperHand hand, bool moving)
    {
        Attach(carry.Item, slot.Socket, moving);
        carry.Item.Dress(carry.Item.Grip(hand).AffineInverse(), moving);
        slot.Held = carry;
    }

    private static void Attach(HandheldItem item, Node3D parent, bool moving)
    {
        if (item.GetParent() == null) parent.AddChild(item);
        else if (item.GetParent() != parent) item.Reparent(parent, moving);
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
            if (slot.Pickup is { } pickup)
            {
                slot.Held.Item.GlobalTransform = pickup.Mount.GlobalTransform * pickup.Fit;
                continue;
            }
            float swingWeight = TransferSwing(slot);
            var basis = (i == 0 ? leftBasis : rightBasis) ?? slot.Socket.GetGlobalTransformInterpolated().Basis;
            slot.Held.Item.Advance(basis.Orthonormalized(),
                i == 0 ? leftAcceleration : rightAcceleration, worldWind, swingWeight, delta);
        }
    }

    private static float TransferSwing(SlotState slot)
    {
        if (slot.Transfer == null) return 1;
        return slot.Phase switch
        {
            TransferPhase.Approaching => 1 - Mathf.SmoothStep(.12f, .89f, slot.Progress),
            TransferPhase.Withdrawing => Mathf.SmoothStep(.40f, 1, slot.Progress),
            _ => 0
        };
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
