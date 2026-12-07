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

    private VoyageBeacon? _tunedBeacon;
    private HashSet<string> _allowedBeaconIds;
    private Func<string, bool> _isBeaconCompleted;
    private VoyageBeacon BearingTarget => _tunedBeacon ?? _chart.BeaconFrom(_chart.HomeBerth.Id);
    internal bool AllowsInteractionInput => HasPatrolInput &&
        (_pending == null ? _approachBlock.IsBlocked || _player.HasControlInput : _loadingSeconds >= RestoreWarningSeconds);
    internal bool CanRetryGeometry => _approachBlock.State == ApproachState.Retryable;
    internal bool AllowsHandInput => HasPatrolInput && _pending == null && !_approachBlock.IsBlocked && _player.HasControlInput;

    private bool CanLeaveHelm => AllowsHandInput && _player.Piloting && !_player.PresentingBoatTransfer;

    internal void ClearPendingInteraction()
    {
        _player.CancelInteractions();
        SetHintText(_noticeTime > 0f ? _notice : "");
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
            case Kind.RaiseAnchor:
                _windlassCommand = kind;
                _boat.Panel.SetAnchorState(CurrentAnchorState());
                break;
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

    internal event System.Action BeaconCycled;
    internal event System.Action HelmPanelUsed;
    internal event System.Action<float> SoundingMeasured;

    private void TuneBeacon()
    {
        var next = _chart.NextBeacon(BearingTarget, null, IsBeaconAllowed);
        _tunedBeacon = next;
        BeaconCycled?.Invoke();
        NotifyPlayer(FormatBeaconDestination(next));
    }

    internal void TuneBeaconToHome() => _tunedBeacon = _chart.BeaconFrom("");

    private void RestoreTunedBeacon(string id)
    {
        if (id == null) return;
        if (!_chart.TryGetBeacon(id, out var beacon))
            throw new InvalidOperationException($"The restored bearing target '{id}' does not belong to the chart.");
        if (IsBeaconAllowed(beacon)) _tunedBeacon = beacon;
    }

    internal void SetBeaconFilter(IReadOnlyCollection<string> coastIds, Func<string, bool> isCompleted = null)
    {
        ArgumentNullException.ThrowIfNull(coastIds);
        if (coastIds.Count == 0) throw new ArgumentException("At least one charted beacon must remain enabled.", nameof(coastIds));
        var allowed = new HashSet<string>(coastIds.Count, StringComparer.Ordinal);
        foreach (string id in coastIds)
        {
            if (string.IsNullOrWhiteSpace(id) || !_chart.TryGetBeacon(id, out _))
                throw new ArgumentException($"Unknown voyage beacon coast '{id}'.", nameof(coastIds));
            allowed.Add(id);
        }
        _allowedBeaconIds = allowed;
        _isBeaconCompleted = isCompleted;
        if (!IsBeaconAllowed(BearingTarget))
        {
            var home = _chart.BeaconFrom("");
            _tunedBeacon = IsBeaconAllowed(home) ? home : _chart.NextBeacon(BearingTarget, null, IsBeaconAllowed);
        }
    }

    internal void ClearBeaconFilter()
    {
        _allowedBeaconIds = null;
        _isBeaconCompleted = null;
    }

    private bool IsBeaconAllowed(VoyageBeacon beacon) =>
        _allowedBeaconIds == null || _allowedBeaconIds.Contains(beacon.Id);

    private string FormatBeaconDestination(VoyageBeacon beacon)
    {
        string name = LocalCoastName(beacon);
        string text = !string.IsNullOrWhiteSpace(name) && !string.Equals(name, beacon.Callsign, StringComparison.OrdinalIgnoreCase)
            ? UiText.Format("UI_VOYAGE_DESTINATION_NAMED", beacon.Callsign, name)
            : UiText.Format("UI_VOYAGE_DESTINATION", beacon.Callsign);
        return _isBeaconCompleted?.Invoke(beacon.Id) == true
            ? UiText.Format("UI_VOYAGE_DESTINATION_DONE", text)
            : text;
    }

    private static string LocalCoastName(VoyageBeacon beacon) => beacon.Id switch
    {
        "watch_station" => UiText.Label("UI_COAST_WATCH"),
        "kittiwake" => UiText.Label("UI_COAST_KITTIWAKE"),
        "legacy_watch" => UiText.Label("UI_COAST_LEGACY"),
        "spit_shoal" => UiText.Label("UI_COAST_SPIT"),
        "wrack_cove" => UiText.Label("UI_COAST_WRACK"),
        "shoal_atoll" => UiText.Label("UI_COAST_SHOAL"),
        _ => beacon.DisplayName,
    };

    private void OperatePanel(HelmButton key)
    {
        switch (key)
        {
            case HelmButton.Sounding:
                float depth = SoundBoatDepth(Xz(_boat.GlobalPosition));
                if (Leviathans is { } leviathans && leviathans.TrySampleFalseBottomDepth(_frame.ChartPoint(Xz(_boat.GlobalPosition)), out float beastBackDepth))
                    depth = Mathf.Min(depth, beastBackDepth);
                SoundingMeasured?.Invoke(depth);
                NotifyPlayer(UiText.Format("UI_VOYAGE_SOUNDING", Mathf.Max(0, depth)));
                break;
            case HelmButton.Bearing: TuneBeacon(); break;
            case HelmButton.Anchor: HelmPanelUsed?.Invoke(); ToggleAnchorFromHelm(); break;
            case HelmButton.Hydrophone: ToggleOffshoreHydrophone(); break;
            case HelmButton.LeaveHelm:
                HelmPanelUsed?.Invoke();
                if (CanLeaveHelm) _player.AnimateHelmExit();
                break;
            default: OperateBoatSystem(key); break;
        }
    }

}
