using Godot;
using Watcher.Domain.Keeper;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const string WatchCot = "WatchRoom/IronBed/RestPoint";
    private const float CotReachMeters = 1.65f, CotFacingCosine = .82f;
    private const float CotHeightAboveFloorMin = .25f, CotHeightAboveFloorMax = .7f;
    private Marker3D _restPoint;
    internal event System.Action KeeperRested;

    private void PrepareKeeperRest()
    {
        _station.RegionActorAdded += BindKeeperRest;
        BindKeeperRest(_station.GetNodeOrNull<Quarters>(WatchQuarters));
    }

    private void BindKeeperRest(Node3D region)
    {
        if (region is Quarters quarters && quarters == _station.GetNodeOrNull<Quarters>(WatchQuarters))
            _restPoint = quarters.GetNode<Marker3D>(WatchCot);
    }

    private void ReleaseKeeperRest()
    {
        if (IsInstanceValid(_station)) _station.RegionActorAdded -= BindKeeperRest;
        _restPoint = null;
    }

    private PatrolInteractionChoice KeeperRestChoice()
    {
        if (!_player.Vitals.CanHeal || !_player.CanInspectHooks || _player.InspectingHooks ||
            !_player.HasCurrentFloor || _player.TelescopeRaise > 0f || !IsInstanceValid(_restPoint) ||
            !_restPoint.IsInsideTree() || _restPoint.IsQueuedForDeletion()) return default;
        var feet = _restPoint.ToLocal(_player.GlobalPosition);
        if (feet.X > 0f || feet.Y < -CotHeightAboveFloorMax || feet.Y > -CotHeightAboveFloorMin) return default;
        var choice = AimAt(Kind.RestAtCot, _restPoint, _restPoint.GlobalPosition, "watch_quarters_cot");
        return choice.DistanceSquared <= CotReachMeters * CotReachMeters && choice.Facing >= CotFacingCosine
            ? choice : default;
    }

    private void RestAtCot(Node3D target)
    {
        var choice = KeeperRestChoice();
        if (!choice.Offered || !ReferenceEquals(choice.Target, target) ||
            !ClearHookRay(_player.Lens.GlobalPosition, target.GlobalPosition)) return;
        if (_player.Vitals.TryHeal(KeeperVitals.FullHealth))
        {
            KeeperRested?.Invoke();
            NotifyPlayer(UiText.Label("UI_KEEPER_RESTED"));
        }
    }
}
