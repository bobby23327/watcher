using Godot;
using System;
using System.Collections.Generic;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const float HelmReach = 2.3f;
    private static readonly float HelmBoardingPitch = Mathf.DegToRad(-17f);
    private const float DeckArrivalTolerance = 0.24f;
    private const float InstrumentRange = 5f;
    private const int HelmExitButtonInset = 22;
    private const float HelmExitButtonHeight = 40f;

    private VoyageBeacon? _tunedBeacon;
    private Button _helmExitButton;
    private bool _helmExitRequested;
    private VoyageBeacon BearingTarget => _tunedBeacon ?? _chart.BeaconFrom(_chart.HomeBerth.Id);
    internal bool AllowsInteractionInput => HasPatrolInput &&
        (_pending == null ? _approachBlock.IsBlocked || _player.HasControlInput : _loadingSeconds >= RestoreWarningSeconds);
    internal bool CanRetryGeometry => _approachBlock.State == ApproachState.Retryable;
    internal bool AllowsHandInput => HasPatrolInput && _pending == null && !_approachBlock.IsBlocked && _player.HasControlInput;

    private bool CanLeaveHelm => AllowsHandInput && _player.Piloting && !_player.PresentingBoatTransfer;
    private bool CanClickHelmExit => CanLeaveHelm && _player.UsingHelmPanel;

    private void PrepareHelmExitButton()
    {
        _helmExitButton = new Button
        {
            Name = "LeaveHelmButton",
            FocusMode = Control.FocusModeEnum.None,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            GrowHorizontal = Control.GrowDirection.Begin,
            CustomMinimumSize = new(0f, HelmExitButtonHeight),
            Disabled = true,
            Visible = false,
        };
        _promptLayer.AddChild(_helmExitButton);
        RefreshHelmExitLabel();
        _helmExitButton.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight,
            Control.LayoutPresetMode.Minsize, HelmExitButtonInset);
        _player.HelmPanelModeChanged += PresentHelmExitButton;
        UiText.LanguageChanged += RefreshHelmExitLabel;
    }

    private void PresentHelmExitButton()
    {
        bool visible = CanLeaveHelm;
        bool disabled = !visible || !_player.UsingHelmPanel;
        if (_helmExitButton.Visible == visible && _helmExitButton.Disabled == disabled) return;
        _helmExitButton.Visible = visible;
        _helmExitButton.Disabled = disabled;
        RefreshHelmExitLabel();
    }

    private void RefreshHelmExitLabel()
    {
        string label = PatrolInteractionLabel.For(Kind.LeaveHelm, _boat.Seat);
        if (_helmExitButton.Disabled && _player.ShowButtonHints)
        {
            string inspect = ControlPrompt.For(ControlCatalog.Inspect, BindingDevice.KeyboardMouse);
            label += ControlText.Local($" · 按住 {inspect}", $" · Hold {inspect}");
        }
        _helmExitButton.Text = label;
    }

    internal bool ReceiveHelmExitClick(InputEvent input)
    {
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click ||
            !CanClickHelmExit || !_helmExitButton.IsVisibleInTree() ||
            !_helmExitButton.GetGlobalRect().HasPoint(click.Position)) return false;
        _helmExitRequested = true;
        return true;
    }

    private void StepHelmExitButton()
    {
        if (!_helmExitRequested) return;
        _helmExitRequested = false;
        if (CanLeaveHelm) _player.AnimateHelmExit();
    }

    internal void ClearPendingInteraction()
    {
        _helmExitRequested = false;
        _player.CancelInteractions();
        if (IsInstanceValid(_hint)) _hint.Text = _noticeTime > 0f ? _notice : "";
    }

    internal (PatrolInteractionChoice Use, PatrolInteractionChoice Bearing) InteractionChoices() =>
        ReadInteractionChoices(null);

    internal void CollectInteractionChoices(List<PatrolInteractionChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ReadInteractionChoices(choices);
    }

    private (PatrolInteractionChoice Use, PatrolInteractionChoice Bearing) ReadInteractionChoices(
        List<PatrolInteractionChoice> choices)
    {
        if (!HasPatrolInput) return default;
        if (_pending != null || _approachBlock.IsBlocked)
            return (OfferUse(PlacementChoice(), choices), default);
        if (!_player.HasControlInput || !IsInstanceValid(_boat) || !_boat.IsInsideTree() || _boat.IsQueuedForDeletion()) return default;
        if (_player.IsClimbing || _player.PresentingBoatTransfer) return default;
        if (_player.Piloting) return HelmChoices(choices);
        if (IsAboard()) return (DeckUseChoice(choices), default);
        return _player.CurrentMedium == SurveyWalker.Medium.Land ? (ShoreUseChoice(choices), default) : default;
    }

    private (PatrolInteractionChoice Use, PatrolInteractionChoice Bearing) HelmChoices(
        List<PatrolInteractionChoice> choices)
    {
        var leave = OfferUse(new(Kind.LeaveHelm, _boat.Seat), choices);
        PatrolInteractionChoice bearing = _chart.Berths.Count > 2 ? new(Kind.TuneBearing, _boat.BearingReceiver) : default;
        if (choices != null) PatrolInteraction.OfferCandidate(choices, bearing);
        return (leave, bearing);
    }

    private PatrolInteractionChoice ShoreUseChoice(List<PatrolInteractionChoice> choices)
    {
        var best = OfferUse(PunchClockChoice(), choices);
        best = OfferUse(KeeperRestChoice(), choices, best);
        best = OfferUse(StrandedFlotsamChoice(), choices, best);
        return OfferUse(SupplyDropChoice(), choices, best);
    }

    private PatrolInteractionChoice PlacementChoice()
    {
        if (_pending != null)
            return _loadingSeconds >= RestoreWarningSeconds ? new(Kind.RetryPlacement, this) : default;
        return CanRetryGeometry ? new(Kind.RetryGeometry, this) : default;
    }

    private PatrolInteractionChoice DeckUseChoice(List<PatrolInteractionChoice> choices)
    {
        var helm = Near(_boat.Seat.GlobalPosition, HelmReach)
            ? AimAt(Kind.TakeHelm, _boat.Seat, _boat.Seat.GlobalPosition, "helm") : default;
        var best = OfferUse(helm, choices);
        best = OfferUse(BoatHookChoice(), choices, best);
        best = OfferUse(AnchorChoice(), choices, best);
        return OfferUse(OffshoreDeckChoice(), choices, best);
    }

    private static PatrolInteractionChoice OfferUse(PatrolInteractionChoice choice, List<PatrolInteractionChoice> choices,
        PatrolInteractionChoice best = default)
    {
        if (choices != null) PatrolInteraction.OfferCandidate(choices, choice);
        return choice.Outranks(best) ? choice : best;
    }

    private PatrolInteractionChoice AimAt(Kind kind, Node3D target, Vector3 point, string id) =>
        PatrolInteractionChoice.Aim(kind, target, point, _player.Lens, id);

    private bool IsAboard()
    {
        if (_player.Piloting) return true;
        // Boarding places the feet just above the sole before the next floor contact is recorded.
        return _player.CurrentMedium == SurveyWalker.Medium.Land
            && (Near(_boat.DeckExit.GlobalPosition, DeckArrivalTolerance)
                || FootContacts.TryFloor(_player, out var contact) && contact.Collider == _boat);
    }

    private bool Near(Vector3 interaction, float reach) =>
        interaction.DistanceSquaredTo(_player.GlobalPosition) <= reach * reach;

    internal void ExecuteInteraction(Kind kind, Node3D target = null)
    {
        switch (kind)
        {
            case Kind.TakeHelm: TakeHelm(); break;
            case Kind.LeaveHelm: _player.AnimateHelmExit(); break;
            case Kind.LowerAnchor:
            case Kind.RaiseAnchor: _windlassCommand = kind; break;
            case Kind.TakeBoatHook: _boatHook.Take(_player.Lens.GlobalTransform); break;
            case Kind.ReturnBoatHook: ReturnBoatHook(); break;
            case Kind.OpenOffshoreCanister: OpenOffshoreCanister(); break;
            case Kind.RepairOffshoreHull: RepairOffshoreHull(); break;
            case Kind.PunchSaveClock: PunchSaveClock(target); break;
            case Kind.RestAtCot: RestAtCot(target); break;
            case Kind.TakeSupplyDrop: TakeSupplyDrop(target); break;
            case Kind.TakeStrandedFlotsam: TakeStrandedFlotsam(target); break;
            case Kind.TuneBearing: TuneBeacon(); break;
            case Kind.RetryPlacement:
                _loadingSeconds = 0f;
                RetryVoyageGeometry();
                break;
            case Kind.RetryGeometry: RetryVoyageGeometry(); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private void TakeHelm()
    {
        ReturnBoatHook();
        _player.AnimateHelmEntry(_boat, HelmBoardingPitch);
    }

    private void TuneBeacon()
    {
        var next = _chart.NextBeacon(BearingTarget, null);
        _tunedBeacon = next;
        NotifyPlayer(UiText.Format("UI_VOYAGE_DESTINATION", next.Callsign));
    }

    internal void TuneBeaconToHome() => _tunedBeacon = _chart.BeaconFrom("");

    private void OperatePanel(HelmButton key)
    {
        switch (key)
        {
            case HelmButton.Sounding:
                float depth = SoundBoatDepth(Xz(_boat.GlobalPosition));
                NotifyPlayer(UiText.Format("UI_VOYAGE_SOUNDING", Mathf.Max(0, depth)));
                break;
            case HelmButton.Bearing: TuneBeacon(); break;
            case HelmButton.Hydrophone: ToggleOffshoreHydrophone(); break;
            default: OperateBoatSystem(key); break;
        }
    }

}
