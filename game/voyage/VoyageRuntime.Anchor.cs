using Godot;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const float WindlassReach = 1.65f;
    private const float WindlassFacing = 0.76f;
    private const float WindlassHoldSeconds = 1.25f;
    private AnchorWindlass _windlass;
    private float _windlassProgress;

    private bool AnchorDown => _boat.Mooring == BoatMooring.Anchored;

    private PatrolInteractionChoice AnchorChoice()
    {
        if (!CanOperateWindlass()) return default;
        var choice = AimAt(AnchorDown ? Kind.RaiseAnchor : Kind.LowerAnchor, _windlass,
            _windlass.ControlPosition, "anchor-windlass");
        return choice.Facing >= WindlassFacing &&
            ClearHookRay(_player.Lens.GlobalPosition, _windlass.ControlPosition) ? choice : default;
    }

    private bool CanOperateWindlass() =>
        AllowsHandInput && !_player.Piloting && !_player.IsClimbing && !_player.PresentingBoatTransfer &&
        _player.CurrentMedium == SurveyWalker.Medium.Land && !CarryingBoatHook && !_player.InspectingHooks &&
        _player.TelescopeRaise == 0f &&
        _player.Lens.GlobalPosition.DistanceSquaredTo(_windlass.ControlPosition) <= WindlassReach * WindlassReach;

    internal bool ContinuesAnchorHold(PatrolInteractionChoice held) =>
        held.Target == _windlass && held.Kind == (AnchorDown ? Kind.RaiseAnchor : Kind.LowerAnchor) &&
        CanOperateWindlass();

    internal bool AdvanceAnchorHold(Kind kind, float delta)
    {
        _windlassProgress = Mathf.Min(1f, _windlassProgress + delta / WindlassHoldSeconds);
        if (_windlassProgress < 1f)
        {
            _windlass.Present(AnchorDown, kind == Kind.LowerAnchor ? _windlassProgress : -_windlassProgress);
            return false;
        }
        _boat.SetAnchor(kind == Kind.LowerAnchor);
        NotifyPlayer(UiText.Label(AnchorDown ? "UI_VOYAGE_ANCHOR_LOWERED" : "UI_VOYAGE_ANCHOR_RAISED"));
        return true;
    }

    internal void CancelAnchorHold()
    {
        _windlassProgress = 0f;
        if (IsInstanceValid(_windlass) && _windlass.IsInsideTree()) _windlass.Present(AnchorDown, 0f);
    }
}
