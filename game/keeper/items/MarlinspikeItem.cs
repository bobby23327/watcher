using Godot;
using System;

[GlobalClass]
public partial class MarlinspikeItem : HandheldItem, IKeeperHandAction
{
    private MarlinspikeStrike _strike;
    private Marker3D _pryTip;
    internal Vector3 PryTip => _pryTip.Position;
    bool IKeeperHandAction.RetainsHeldItem => true;

    public override void _Ready()
    {
        _pryTip = GetNode<Marker3D>("PryTip");
        SetPhysicsProcess(false);
    }

    protected override void OnUseChanged(bool pressed)
    {
        if (!pressed || _strike != null) return;
        var hand = UsingHand ?? throw new InvalidOperationException("The marlinspike was pressed without a hand.");
        var player = FindHolder();
        if (!player.CanSwingMarlinspike(hand, this) || !player.HandActions.IsFree(hand)) return;
        _strike = new(player, hand, this);
        player.HandActions.Begin(hand, this);
        SetPhysicsProcess(true);
    }

    private PatrolPlayer FindHolder()
    {
        for (var node = GetParent(); node != null; node = node.GetParent())
            if (node is PatrolPlayer player) return player;
        throw new InvalidOperationException("A pressed marlinspike must belong to the keeper.");
    }

    public override void _PhysicsProcess(double delta)
    {
        var strike = _strike ?? throw new InvalidOperationException("The marlinspike has no active swing.");
        if (!strike.Advance((float)delta)) strike.Player.HandActions.End(strike.Hand, this);
    }

    public bool TryGetContact(PatrolPlayer player, KeeperHand hand, out KeeperHandContact contact)
    {
        var strike = _strike ?? throw new InvalidOperationException("The marlinspike has no active swing.");
        if (strike.Player != player || strike.Hand != hand)
            throw new InvalidOperationException("The marlinspike swing was sampled by another hand.");
        contact = strike.Contact();
        return true;
    }

    public void Released(KeeperHand hand)
    {
        _strike = null;
        SetPhysicsProcess(false);
    }
}
