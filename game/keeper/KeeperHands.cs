using Godot;
using System;

[GlobalClass]
public partial class KeeperHands : Node
{
    [Export] public PackedScene InitialLeftItem { get; set; }
    [Export] public PackedScene InitialRightItem { get; set; }

    private readonly Node3D[] _sockets = new Node3D[2];
    private readonly HandheldItem[] _items = new HandheldItem[2];
    private bool _stowed;

    public override void _Ready()
    {
        var bones = GetNode<Skeleton3D>("../Model/Skeleton3D");
        _sockets[0] = MakeSocket(bones, "HandL", new(-.003f,.061f,-.084f));
        _sockets[1] = MakeSocket(bones, "HandR", new(-.056f,.006f,-.127f));
        if (InitialLeftItem != null) Equip(KeeperHand.Left, InitialLeftItem.Instantiate<HandheldItem>());
        if (InitialRightItem != null) Equip(KeeperHand.Right, InitialRightItem.Instantiate<HandheldItem>());
    }

    private static Node3D MakeSocket(Skeleton3D bones, string name, Vector3 gripOffset)
    {
        if (bones.FindBone(name) < 0) throw new InvalidOperationException($"Missing hand bone {name}.");
        var attachment = new BoneAttachment3D { Name = name + "Attachment", BoneName = name };
        bones.AddChild(attachment);
        var socket = new Node3D { Name = "Grip", Position = gripOffset };
        attachment.AddChild(socket);
        return socket;
    }

    private static int Slot(KeeperHand hand) => hand switch
    {
        KeeperHand.Left => 0,
        KeeperHand.Right => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(hand))
    };

    public HandheldItem GetEquipped(KeeperHand hand) => _items[Slot(hand)];

    // Ownership of a displaced item returns to the caller (inventory, drop, or Free).
    public HandheldItem Equip(KeeperHand hand, HandheldItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        int i = Slot(hand);
        if (_sockets[i] == null) throw new InvalidOperationException("Hand sockets are not ready.");
        if (item.GetParent() != null) throw new ArgumentException("Detach the item before equipping it.", nameof(item));
        var fit = item.Fit(hand);
        var previous = Unequip(hand);
        item.Mount(fit);
        _sockets[i].AddChild(item);
        _items[i] = item;
        return previous;
    }

    public HandheldItem Unequip(KeeperHand hand)
    {
        int i = Slot(hand);
        var item = _items[i];
        if (item == null) return null;
        _sockets[i].RemoveChild(item);
        item.Transform = Transform3D.Identity;
        _items[i] = null;
        return item;
    }

    internal void Stow(bool stowed)
    {
        if (_stowed == stowed) return;
        _stowed = stowed;
        foreach (var socket in _sockets) socket.Visible = !stowed;
    }

    internal float Extension(KeeperHand hand) => _stowed ? 1 : GetEquipped(hand)?.FingerExtension ?? 1;

    internal void Advance(float impulse, float delta)
    {
        if (_stowed) return;
        for (int i = 0; i < _items.Length; i++)
            _items[i]?.Swing(_sockets[i].GlobalBasis, impulse, delta);
    }
}
