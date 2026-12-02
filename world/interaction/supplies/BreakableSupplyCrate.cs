using Godot;
using System;
using Watcher.Domain.Acoustics;

public partial class BreakableSupplyCrate : StaticBody3D
{
    [Export] public string SourceId { get; set; } = "";
    [Export] public SupplyDropTable DropTable { get; set; }

    private const int SplitLidDamage = 2;
    private const float ImpactPitchStep = .07f;
    private Node3D _model, _lidCrack, _splitLid;
    private CollisionShape3D _shell;
    private Marker3D _dropPoint;
    private AudioStreamPlayer3D _impact, _collapse;
    private SupplyInventory _inventory;
    private SupplyCrateTimbers _timbers;
    private SupplyPickup _pickup;
    private ImmersionAudio _audio;

    public override void _Ready()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(SourceId);
        ArgumentNullException.ThrowIfNull(DropTable);
        DropTable.Validate();
        _model = GetNode<Node3D>("Model");
        _lidCrack = GetNode<Node3D>("Model/LidCrack");
        _splitLid = GetNode<Node3D>("Model/SplitLid");
        _shell = GetNode<CollisionShape3D>("Shell");
        _dropPoint = GetNode<Marker3D>("DropPoint");
        _impact = GetNode<AudioStreamPlayer3D>("Impact");
        _collapse = GetNode<AudioStreamPlayer3D>("Collapse");
    }

    internal void Bind(SupplyInventory inventory, SupplyCrateTimbers timbers, ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(timbers);
        ArgumentNullException.ThrowIfNull(audio);
        if (_inventory != null) throw new InvalidOperationException($"{SourceId} already has a supply owner.");
        var state = inventory.ReadBox(SourceId);
        (_inventory, _timbers, _audio) = (inventory, timbers, audio);
        Present(state);
    }

    internal void Unbind()
    {
        (_inventory, _timbers, _audio) = (null, null, null);
        if (IsInsideTree() && !IsQueuedForDeletion()) Present(default);
    }

    internal bool Strike(Vector3 point)
    {
        if (_inventory == null || IsQueuedForDeletion()) return false;
        int damage = _inventory.ReadBox(SourceId).Damage;
        if (damage == SupplyBoxState.BrokenDamage) return false;

        int nextDamage = damage + 1;
        var next = nextDamage == SupplyBoxState.BrokenDamage ? DropTable.Resolve(_inventory.RunSeed, SourceId)
            : new SupplyBoxState(nextDamage, SupplyDropStatus.Unresolved);
        _inventory.RecordBox(SourceId, next);
        Present(next);
        PlayImpact(nextDamage, point);
        return true;
    }

    private void PlayImpact(int damage, Vector3 point)
    {
        bool broken = damage == SupplyBoxState.BrokenDamage;
        var player = broken ? _collapse : _impact;
        player.GlobalPosition = point;
        player.PitchScale = 1f - (damage - 1) * ImpactPitchStep;
        player.Bus = _audio.NearBus;
        _audio.Voices.Play(player, AcousticVoiceClass.Focus);
        if (!broken) return;
        _timbers.Scatter(GlobalTransform.Orthonormalized(), ToLocal(point));
        _audio.CaptionKey("UI_CAPTION_SUPPLY_CRATE_BROKEN", point, AcousticCaptionPriority.Interaction);
    }

    private void Present(SupplyBoxState state)
    {
        bool intact = state.Damage < SupplyBoxState.BrokenDamage;
        _model.Visible = intact;
        _shell.Disabled = !intact;
        _lidCrack.Visible = state.Damage is > 0 and < SplitLidDamage;
        _splitLid.Visible = state.Damage >= SplitLidDamage;
        if (state.DropStatus == SupplyDropStatus.Available) ShowPickup(state.ItemId);
        else RemovePickup();
    }

    internal bool Offers(SupplyPickup pickup) =>
        _inventory != null && ReferenceEquals(_pickup, pickup) && pickup.IsInsideTree() && !pickup.IsQueuedForDeletion();

    internal bool TryTake(SupplyPickup pickup)
    {
        if (!Offers(pickup) || !_inventory.TryClaimBoxDrop(SourceId)) return false;
        RemovePickup();
        return true;
    }

    private void ShowPickup(string itemId)
    {
        if (_pickup != null) throw new InvalidOperationException($"{SourceId} already displays a supply drop.");
        _pickup = DropTable.PickupFor(itemId).Instantiate<SupplyPickup>();
        _pickup.Configure(this, itemId);
        _dropPoint.AddChild(_pickup);
    }

    private void RemovePickup()
    {
        if (_pickup == null) return;
        _pickup.Hide();
        _pickup.CollisionLayer = 0;
        _pickup.QueueFree();
        _pickup = null;
    }
}
