using Godot;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const float WindlassReach = 1.65f;
    private const float WindlassFacing = 0.76f;
    private const float WindlassTravelSeconds = 1.25f;
    private AnchorWindlass _windlass;
    private Kind _windlassCommand;
    private float _windlassElapsed;

    private bool AnchorDown => _boat.Mooring == BoatMooring.Anchored;

    private PatrolInteractionChoice AnchorChoice()
    {
        if (_windlassCommand != Kind.None || !CanOperateWindlass()) return default;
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

    private void StepWindlass(float delta)
    {
        if (_windlassCommand == Kind.None) return;
        bool lower = _windlassCommand == Kind.LowerAnchor;
        _windlassElapsed += delta;
        if (_windlassElapsed < WindlassTravelSeconds)
        {
            float progress = _windlassElapsed / WindlassTravelSeconds;
            _windlass.Present(AnchorDown, lower ? progress : -progress);
            return;
        }
        _boat.SetAnchor(lower);
        ResetWindlass();
        NotifyPlayer(UiText.Label(AnchorDown ? "UI_VOYAGE_ANCHOR_LOWERED" : "UI_VOYAGE_ANCHOR_RAISED"));
    }

    private void ResetWindlass()
    {
        _windlassCommand = Kind.None;
        _windlassElapsed = 0f;
        _windlass.Present(AnchorDown, 0f);
    }
}
