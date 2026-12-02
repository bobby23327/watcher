using Godot;
using System;
using System.Collections.Generic;

internal sealed partial class VoyageRuntime
{
    private const string SupplyTimbersScene = "res://world/interaction/supplies/supply_crate_timbers.tscn";
    private const float SupplyPickupReach = 1.8f;
    private readonly Dictionary<string, BreakableSupplyCrate> _supplyCrates = new(StringComparer.Ordinal);
    private ScopedSceneNodes _stationSupplies, _coastSupplies;
    private SupplyCrateTimbers _supplyTimbers;

    private void PrepareSupplySources()
    {
        var scene = GD.Load<PackedScene>(SupplyTimbersScene)
            ?? throw new InvalidOperationException($"Cannot load {SupplyTimbersScene}.");
        _supplyTimbers = scene.Instantiate<SupplyCrateTimbers>();
        AddChild(_supplyTimbers);
        _stationSupplies = new(_station, node => node is BreakableSupplyCrate, RegisterSupply, ForgetSupply);
        _coastSupplies = new(_stream, node => node is BreakableSupplyCrate, RegisterSupply, ForgetSupply);
    }

    private void RegisterSupply(Node node)
    {
        var crate = (BreakableSupplyCrate)node;
        if (_supplyCrates.ContainsKey(crate.SourceId))
            throw new InvalidOperationException($"Duplicate supply source {crate.SourceId}.");
        crate.Bind(Supplies, _supplyTimbers, _station.Audio);
        _supplyCrates.Add(crate.SourceId, crate);
    }

    private void ForgetSupply(Node node)
    {
        var crate = (BreakableSupplyCrate)node;
        if (!_supplyCrates.TryGetValue(crate.SourceId, out var existing) || !ReferenceEquals(existing, crate)) return;
        _supplyCrates.Remove(crate.SourceId);
        crate.Unbind();
    }

    private void FlushSupplySources()
    {
        _stationSupplies.Flush();
        _coastSupplies.Flush();
    }

    private void ReleaseSupplySources()
    {
        _stationSupplies?.Dispose();
        _coastSupplies?.Dispose();
        foreach (var crate in _supplyCrates.Values)
            if (IsInstanceValid(crate)) crate.Unbind();
        _supplyCrates.Clear();
    }

    private void RebaseSupplyTimbers(Vector3 shift) => _supplyTimbers.Rebase(shift);

    private PatrolInteractionChoice SupplyDropChoice()
    {
        if (_player.CurrentMedium != SurveyWalker.Medium.Land || _player.InspectingHooks ||
            _player.CurrentMovement == PatrolPlayer.Movement.Climbing) return default;
        if (!SupplyTargetRay.TryHit(_player, SupplyPickupReach, out var hit, SupplyTargetRay.PickupLayer) ||
            hit.Collider is not SupplyPickup pickup || !pickup.Source.Offers(pickup)) return default;
        return AimAt(PatrolInteractionKind.TakeSupplyDrop, pickup, hit.Point, pickup.Source.SourceId);
    }

    private void TakeSupplyDrop(Node3D target)
    {
        if (target is not SupplyPickup pickup)
            throw new ArgumentException("A supply interaction requires a world pickup.", nameof(target));
        if (ReferenceEquals(SupplyDropChoice().Target, pickup)) pickup.Source.TryTake(pickup);
    }
}
