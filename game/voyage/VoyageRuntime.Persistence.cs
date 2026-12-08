using Godot;
using System;
using System.IO;
using System.Threading.Tasks;
using Watcher.Domain.Environment;
using Watcher.Domain.Investigation;
using Watcher.Domain.Keeper;

internal sealed partial class VoyageRuntime
{
    private const float RestoreWarningSeconds = 8f;
    private const float UnsafeFallSpeedMetersPerSecond = -4.5f;
    private VoyageStorage _storage;
    private InvestigationJournal _investigation;
    private enum PlacementIntent { Resume, ResumeAtBerth, Recovery, KeeperCheckpoint, KeeperCheckpointAtBerth, EvacuationColdOpen }
    private enum SavePayment { Free, Card, Checkpoint }
    internal enum SaveOutcome { Saved, AwaitingPlacement, NoCards, FutureVersion, Oversized, Failed }
    private sealed record Placement(VoyageSnapshot Snapshot, PlacementIntent Intent, VoyageSaveSource? Source = null)
    {
        internal bool RestoresKeeperCheckpoint => Intent is PlacementIntent.KeeperCheckpoint or PlacementIntent.KeeperCheckpointAtBerth;
    }
    private sealed record KeeperRestorePreparation(ulong ProcessFrame, PatrolBoxSalvage.RestorePlan Equipment);
    private sealed record SaveWrite(Task<VoyageKeeperCheckpoint> Work, SavePayment Payment, VoyageSnapshot Snapshot, Action<SaveOutcome> Receipt);
    private readonly record struct HullMotion(Vector3 Linear, Vector3 Angular, bool Frozen);
    private Placement _pending;
    private KeeperRestorePreparation _keeperRestore;
    private VoyageKeeperCheckpoint _keeperCheckpoint;
    private SaveWrite _saveWrite;
    private bool _keeperRestoreAfterSave;
    private bool _pendingPhaseCheckpoint;
    private HullMotion? _departureMotion;
    private float _loadingSeconds;
    private bool _openingAtDefaultQuay;
    internal SupplyInventory Supplies { get; private set; }
    internal bool IsSaveInFlight => _saveWrite != null;
    internal bool HasPendingPhaseCheckpoint => _pendingPhaseCheckpoint;
    internal long CheckpointSequence => _keeperCheckpoint?.PunchSequence ?? 0;
    internal Func<EvacuationResumeState?> CaptureEvacuationState { get; set; }
    internal EvacuationResumeState? LastRestoredEvacuationState { get; private set; }
    internal event Action<EvacuationResumeState?> SavedStateRestored;
    internal bool IsSavePending => IsPlacing || _player.PresentingBoatTransfer ||
        _player.IsClimbing || _player.Vitals.Health <= 0f;

    private void PrepareSupplyInventory(VoyageLoadResult saved) =>
        Supplies = new(saved.HasSnapshot ? saved.Snapshot.Supplies : null, saved.LegacySupplySeed);

    internal bool RestoredSavedLanding { get; private set; }
    internal bool OpeningPlacementReady => _pending == null && !_approachBlock.IsBlocked &&
        (!_openingAtDefaultQuay || _stream.RequiredReady(Xz(_chart.HomeBerth.Land)));
    internal bool ShowsOpeningRecovery => IsPlacing && _loadingSeconds >= RestoreWarningSeconds;

    internal void RequireOpeningCollision()
    {
        if (_openingAtDefaultQuay && !FootContacts.TryPlant(_player, _player.GlobalPosition, out _))
            throw new InvalidOperationException("The WATCH quay must provide a floor at the starting position.");
    }

    private void OpenSavedVoyage(VoyageOpeningPlan.Departure departure)
    {
        var result = departure.Saved;
        if (result.Status == VoyageLoadStatus.Missing && departure.OpeningSnapshot is { } opening)
        {
            _openingAtDefaultQuay = false;
            BeginPlacement(new(opening, PlacementIntent.EvacuationColdOpen));
            RestoreOpenWaterVoyage(opening.Player.Position);
            return;
        }
        _keeperCheckpoint = result.HasSnapshot ? result.KeeperCheckpoint : new(CreateSnapshot());
        if (result.Status == VoyageLoadStatus.Missing) return;
        if (result.HasSnapshot)
        {
            BeginPlacement(new(result.Snapshot, PlacementIntent.Resume, result.Source));
            if (_offshoreOpening != null) RestoreOpenWaterVoyage(result.Snapshot.Player.Position);
            if (result.Status == VoyageLoadStatus.RecoveredBackup)
                GD.PushWarning($"Voyage restored from backup. {result.Detail}");
            return;
        }
        GD.PushWarning($"Voyage save could not be restored. {result.Detail}");
        NotifyPlayer(result.RequiresProtection
            ? ProtectedSaveNotice(result.Status)
            : UiText.Label("UI_VOYAGE_CORRUPT_SAVE"));
    }

    internal void ClearSavedFiles()
    {
        _pendingPhaseCheckpoint = false;
        if (_saveWrite != null) FinishSave(present: false);
        _storage.DeleteFiles();
    }

    private void RestoreOpenWaterVoyage(VoyageSavePosition position)
    {
        // This saved helm is clear of shore contacts, so it can be restored before the first gameplay draw.
        RebaseNear(Local(position));
        CompletePlacement();
        Sea.SetVoyageHelm(true);
        _stationDetail.Update(Xz(position), atHelm: true);
        _station.Ocean.PrepareVoyageView(_player.Lens);
        if (!_boatVisuals) return;
        var boatPosition = _boat.GlobalPosition;
        PresentBoatLighting(0f, boatPosition, boatPosition.DistanceSquaredTo(_player.GlobalPosition), advancing: false);
    }

    internal void BindInvestigation(InvestigationJournal investigation)
    {
        ArgumentNullException.ThrowIfNull(investigation);
        if (_investigation != null) throw new InvalidOperationException("The voyage already has an investigation journal.");
        _investigation = investigation;
    }

    internal bool SaveNow()
    {
        var outcome = SaveForExit();
        NotifyPlayer(outcome == SaveOutcome.Saved ? UiText.Label("UI_VOYAGE_SAVED") : SaveNotice(outcome));
        return outcome == SaveOutcome.Saved;
    }

    internal SaveOutcome SaveForExit()
    {
        if (_saveWrite != null) FinishSave();
        bool commitPendingCheckpoint = _pendingPhaseCheckpoint && !IsFallingFast();
        var rejected = BeginSave(commitPendingCheckpoint ? SavePayment.Checkpoint : SavePayment.Free);
        var outcome = rejected ?? FinishSave();
        if (commitPendingCheckpoint && outcome == SaveOutcome.Saved) _pendingPhaseCheckpoint = false;
        return outcome;
    }

    private SaveOutcome? BeginSave(SavePayment payment, Action<SaveOutcome> receipt = null)
    {
        if (IsSavePending) return SaveOutcome.AwaitingPlacement;
        if (_saveWrite != null) throw new InvalidOperationException("Only one voyage save can be in flight.");
        bool punch = payment != SavePayment.Free;
        bool spendsCard = payment == SavePayment.Card;
        var supplies = spendsCard ? Supplies.ReserveSaveCard() : Supplies.Capture();
        if (supplies == null) return SaveOutcome.NoCards;
        try
        {
            var snapshot = CreateSnapshot(supplies);
            var checkpoint = RequireKeeperCheckpoint();
            _saveWrite = new(_storage.WriteAsync(snapshot, checkpoint, punch), payment, snapshot, receipt);
        }
        finally
        {
            if (spendsCard && _saveWrite == null) Supplies.SettleSaveCard(committed: false);
        }
        return null;
    }

    private SaveOutcome FinishSave(bool present = true)
    {
        var write = _saveWrite;
        bool committed = false;
        SaveOutcome outcome;
        try
        {
            _keeperCheckpoint = write.Work.GetAwaiter().GetResult();
            committed = true;
            outcome = SaveOutcome.Saved;
        }
        catch (VoyageProtectedSaveException failure)
        {
            GD.PushWarning($"Voyage save was preserved: {failure.Message}");
            outcome = ProtectedSaveOutcome(failure.Status);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            GD.PushWarning($"Cannot save the voyage: {failure.Message}");
            if (write.Payment == SavePayment.Checkpoint)
                _keeperCheckpoint = new(write.Snapshot, _keeperCheckpoint?.PunchSequence ?? 0);
            outcome = SaveOutcome.Failed;
        }
        finally
        {
            _saveWrite = null;
            if (write.Payment == SavePayment.Card) Supplies.SettleSaveCard(committed);
        }
        if (present) write.Receipt?.Invoke(outcome);
        return outcome;
    }

    private void PollSave()
    {
        if (_saveWrite is { Work.IsCompleted: false }) return;
        if (_saveWrite != null) FinishSave();
        if (_keeperRestoreAfterSave)
        {
            _keeperRestoreAfterSave = false;
            _pendingPhaseCheckpoint = false;
            RestoreKeeperCheckpoint();
            return;
        }
        if (!_pendingPhaseCheckpoint) return;
        if (_player.Vitals.IsDown)
        {
            _pendingPhaseCheckpoint = false;
            return;
        }
        if (!CanCapturePhaseCheckpointNow()) return;
        _pendingPhaseCheckpoint = false;
        BeginPhaseCheckpointSave();
    }

    internal void CaptureOpeningCheckpoint()
    {
        if (_player.Vitals.IsDown) return;
        _keeperCheckpoint = new(CreateSnapshot(), _keeperCheckpoint?.PunchSequence ?? 0);
    }

    internal void RequestPhaseCheckpoint()
    {
        if (_player.Vitals.IsDown) return;
        if (!CanCapturePhaseCheckpointNow())
        {
            _pendingPhaseCheckpoint = true;
            return;
        }
        _pendingPhaseCheckpoint = false;
        BeginPhaseCheckpointSave();
    }

    private bool CanCapturePhaseCheckpointNow() =>
        !IsSavePending && _saveWrite == null && !IsFallingFast();

    private bool IsFallingFast() => !_player.Piloting && !_player.IsDebugFlying &&
        _player.CurrentMedium == SurveyWalker.Medium.Land && _player.Velocity.Y < UnsafeFallSpeedMetersPerSecond;

    private void BeginPhaseCheckpointSave()
    {
        _keeperCheckpoint ??= new(CreateSnapshot());
        if (BeginSave(SavePayment.Checkpoint) == SaveOutcome.AwaitingPlacement)
            _pendingPhaseCheckpoint = true;
    }

    private VoyageKeeperCheckpoint RequireKeeperCheckpoint() => _keeperCheckpoint ??
        throw new InvalidOperationException("The voyage has no opening or punched keeper checkpoint.");

    internal void RestoreKeeperCheckpoint()
    {
        _pendingPhaseCheckpoint = false;
        if (_pending != null) throw new InvalidOperationException("The voyage already has a pending placement.");
        if (_saveWrite != null)
        {
            _keeperRestoreAfterSave = true;
            return;
        }
        BeginPlacement(new(RequireKeeperCheckpoint().Snapshot, PlacementIntent.KeeperCheckpoint));
    }

    internal bool KeeperCheckpointNeedsRetry => _pending?.RestoresKeeperCheckpoint == true &&
        _loadingSeconds >= RestoreWarningSeconds;

    internal string KeeperCheckpointBlockReason() => KeeperCheckpointNeedsRetry ? PlacementBlockReason() :
        throw new InvalidOperationException("The keeper checkpoint is not awaiting a placement retry.");

    internal void RetrySavePlacement()
    {
        if (_pending == null) return;
        _loadingSeconds = 0f;
        RetryVoyageGeometry();
    }

    private static SaveOutcome ProtectedSaveOutcome(VoyageLoadStatus status) => status switch
    {
        VoyageLoadStatus.FutureVersion => SaveOutcome.FutureVersion,
        VoyageLoadStatus.OversizedUnknownVersion => SaveOutcome.Oversized,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    private static string ProtectedSaveNotice(VoyageLoadStatus status) => SaveNotice(ProtectedSaveOutcome(status));

    internal static string SaveNotice(SaveOutcome outcome) => UiText.Label(outcome switch
    {
        SaveOutcome.AwaitingPlacement => "UI_VOYAGE_SAVE_WAIT",
        SaveOutcome.NoCards => "UI_SAVE_CARDS_EMPTY",
        SaveOutcome.FutureVersion => "UI_VOYAGE_SAVE_FUTURE",
        SaveOutcome.Oversized => "UI_VOYAGE_SAVE_OVERSIZED",
        SaveOutcome.Failed => "UI_VOYAGE_SAVE_FAILED",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    });

    internal VoyageSnapshot CreateSnapshotForTest() => CreateSnapshot();

    private VoyageSnapshot CreateSnapshot(VoyageSupplyState supplies = null)
    {
        var offshore = CaptureOffshore();
        var evacuation = CaptureEvacuationState?.Invoke();
        return new(CapturePlayer(), CaptureBoat(), _chart.HomeBerth.Id, CaptureEnvironment(offshore?.WeatherResume),
            VoyageJournalState.Capture(_investigation), offshore, _player.CaptureKeeper(), supplies ?? Supplies.Capture(),
            evacuation?.LanternClutchEngaged, evacuation?.EmergencyBreakerClosed, evacuation?.ElapsedSeconds);
    }

    private VoyagePlayerState CapturePlayer()
    {
        bool piloting = _player.Piloting;
        bool flying = _player.IsDebugFlying;
        var position = _player.GlobalPosition;
        var velocity = piloting || flying ? Vector3.Zero : _player.Velocity;
        VoyageDeckFeet? deckFeet = null;
        if (!piloting && !flying && _player.CurrentMedium == SurveyWalker.Medium.Land &&
            (Near(_boat.DeckExit.GlobalPosition, DeckArrivalTolerance) || StandsOnBoat()))
        {
            var local = _boat.ToLocal(position);
            deckFeet = new(local.X, local.Y, local.Z);
        }
        return new(SavePosition(position), _player.VoyageYaw, _player.VoyagePitch,
            new(velocity.X, velocity.Y, velocity.Z), piloting, deckFeet, _player.Vitals.Health,
            _player.Vitals.SecondsSinceDamage);
    }

    private VoyageBoatState CaptureBoat()
    {
        var rotation = _boat.GlobalBasis.Orthonormalized().GetEuler();
        var velocity = _boat.LinearVelocity;
        var motion = CaptureHullMotion(rotation);
        var anchor = AnchorDown ? _frame.ChartPosition(new Vector3(_boat.AnchorXZ.X, 0f, _boat.AnchorXZ.Y)) : default;
        return new(SavePosition(_boat.GlobalPosition), rotation.Y, new(velocity.X, motion == null ? 0f : velocity.Y, velocity.Z),
            AnchorDown ? VoyageSaveMooring.Anchored : VoyageSaveMooring.Free, anchor.X, anchor.Z, _boat.AnchorLength, null,
            motion, Equipment: CaptureBoatEquipment(), Propulsion: VoyagePropulsionState.Capture(_boat.HazardFault),
            HullCondition: _boat.HullCondition);
    }

    private VoyageHullMotionState CaptureHullMotion(Vector3 rotation)
    {
        var spin = _boat.AngularVelocity;
        if (Mathf.IsZeroApprox(rotation.X) && Mathf.IsZeroApprox(rotation.Z) && spin.IsZeroApprox() &&
            Mathf.IsZeroApprox(_boat.LinearVelocity.Y)) return null;
        return new(rotation.X, rotation.Z, new(spin.X, spin.Y, spin.Z));
    }

    private VoyageEnvironmentState CaptureEnvironment(OffshoreWeatherResume offshoreWeather)
    {
        var clock = _station.Clock;
        var continuation = clock.CaptureStoryContinuation();
        var story = continuation is { } time
            ? new VoyageStoryTimeState(time.Hour * IslandClock.MinutesPerHour, time.LunarPhase) : null;
        var weather = _station.Ocean;
        return weather.CaptureVoyageWeatherAppearance(new(clock.Hour * IslandClock.MinutesPerHour, (int)weather.Preset,
            clock.PlaybackSeconds, Sea.VoyageWaveTime, story, weather.CaptureCloudWall(), Sea.CaptureVoyageHills(),
            offshoreWeather ?? weather.CaptureFormalResume(), _station.MagneticField.CapturePersistentStoryOverrides()));
    }

    internal void RecoverToBerth()
    {
        PlaceAtSafeBerth(_pending ?? new(CreateSnapshot(), PlacementIntent.Recovery));
    }

    internal void RequestBerthFromMenu()
    {
        RetryVoyageGeometry();
        if (_pending == null)
        {
            _departureMotion = new(_boat.LinearVelocity, _boat.AngularVelocity, _boat.Freeze);
            _boat.Freeze = true;
        }
        RecoverToBerth();
    }

    internal bool TryFinishMenuRecovery()
    {
        if (_pending == null) return true;
        if (_loadingSeconds < RestoreWarningSeconds) return false;
        string reason = PlacementBlockReason();
        AbortManualRecovery();
        NotifyPlayer(UiText.Format("UI_VOYAGE_RETRY_BERTH", reason));
        return true;
    }

    private string PlacementBlockReason()
    {
        var snapshot = _pending.Snapshot;
        var target = PlacementFocus(snapshot);
        if (!_station.CanApproach(target)) return UiText.Label("UI_VOYAGE_LOADING_LANDING");
        string reason = GeometryBlockReason(_frame.ChartPoint(Xz(target)));
        if (!string.IsNullOrWhiteSpace(reason)) return reason;
        var hull = FindBoatLanding(snapshot.Boat).Origin;
        if (!_station.CanApproach(hull)) return UiText.Label("UI_VOYAGE_LOADING_LANDING");
        var hullPoint = _frame.ChartPoint(Xz(hull));
        reason = _stream.BlockedReason(hullPoint);
        if (!string.IsNullOrWhiteSpace(reason)) return reason;
        reason = _obstacleStreaming.BlockedReason(hullPoint, requireVisual: false);
        return string.IsNullOrWhiteSpace(reason) ? UiText.Label("UI_VOYAGE_BERTH_BLOCKED") : reason;
    }

    internal void CancelMenuRecovery()
    {
        if (_pending == null) return;
        bool cancelled = AbortManualRecovery();
        NotifyPlayer(UiText.Label(cancelled ? "UI_VOYAGE_BERTH_CANCELLED" : "UI_VOYAGE_RESUME_WAIT"));
    }

    private bool AbortManualRecovery()
    {
        if (_pending?.Intent != PlacementIntent.Recovery) return false;
        _pending = null;
        _loadingSeconds = 0f;
        RebaseNear(_player.GlobalPosition);
        ReleaseDepartureHull();
        ApplyPlayerControl();
        return true;
    }

    private void ReleaseDepartureHull()
    {
        if (_departureMotion is not { } motion) return;
        _departureMotion = null;
        _boat.Freeze = motion.Frozen;
        _boat.LinearVelocity = motion.Linear;
        _boat.AngularVelocity = motion.Angular;
    }

    private void PlaceAtSafeBerth(Placement placement)
    {
        var intent = placement.Intent switch
        {
            PlacementIntent.Recovery => PlacementIntent.Recovery,
            PlacementIntent.KeeperCheckpoint or PlacementIntent.KeeperCheckpointAtBerth => PlacementIntent.KeeperCheckpointAtBerth,
            _ => PlacementIntent.ResumeAtBerth,
        };
        BeginPlacement(placement with { Snapshot = AtSafeBerth(placement.Snapshot), Intent = intent });
    }

    private VoyageSnapshot AtSafeBerth(VoyageSnapshot snapshot)
    {
        var start = _chart.HomeBerth;
        var boat = VoyageOpeningPlan.AnchorAtLaunchStart(start) with
        {
            Equipment = snapshot.Boat.Equipment,
            Propulsion = snapshot.Boat.Propulsion,
            HullCondition = snapshot.Boat.HullCondition,
        };
        return snapshot with
        {
            Player = WatchCoastMigration.OnDock(start) with
            {
                Health = snapshot.Player.Health,
                KeeperSecondsSinceDamage = snapshot.Player.KeeperSecondsSinceDamage,
            },
            Boat = boat,
        };
    }

    private void BeginPlacement(Placement placement)
    {
        DiscardKeeperRestore();
        CancelBoatHookAttempt();
        _pending = placement;
        _loadingSeconds = 0f;
        ApplyPlayerControl();
    }

    private void StreamPlacementApproach(VoyageSnapshot snapshot)
    {
        var target = PlacementFocus(snapshot);
        var focus = _frame.ChartPoint(Xz(target));
        var hull = _frame.ChartPoint(Xz(FindBoatLanding(snapshot.Boat).Origin));
        StreamVoyageGeometry(focus, hull, WantsHorizon(focus, target.Y));
    }

    private bool AdvancePlacement(float delta)
    {
        if (_pending == null) return false;
        if (_keeperRestore?.ProcessFrame == Engine.GetProcessFrames()) return true;
        var target = PlacementFocus(_pending.Snapshot);
        var chartTarget = _frame.ChartPosition(target);
        var focus = _frame.ChartPoint(Xz(target));
        RebaseNear(target);
        var feet = _frame.LocalPosition(chartTarget);
        var hull = FindBoatLanding(_pending.Snapshot.Boat).Origin;
        var hullPoint = _frame.ChartPoint(Xz(hull));
        if (_station.CanApproach(feet) && _station.CanApproach(hull) && RequiredVoyageGeometry(focus) &&
            _stream.RequiredReady(hullPoint) && _obstacleStreaming.RequiredReady(hullPoint, requireVisual: false))
        {
            CompletePlacement();
            return true;
        }
        _loadingSeconds += delta;
        return true;
    }

    private Vector3 PlacementFocus(VoyageSnapshot snapshot) =>
        VoyageOpeningPlan.LandingFocus(snapshot.Player, FindBoatLanding(snapshot.Boat), Local(snapshot.Player.Position));

    private void CompletePlacement()
    {
        var placement = _pending;
        var snapshot = placement.Snapshot;
        var hull = FindBoatLanding(snapshot.Boat);
        var deckFeet = snapshot.Player.DeckFeet;
        var feet = deckFeet is { } deck ? hull * deck.LocalPosition : Local(snapshot.Player.Position);
        bool hasRoom = snapshot.Player.Driving
            || (deckFeet.HasValue ? HasDeckStandingRoom(hull, feet) : _player.HasStandingRoom(feet));
        if (!hasRoom || SavedHullBlocked(hull))
        {
            DiscardKeeperRestore();
            HandleBlockedPlacement(placement);
            return;
        }
        var keeperState = placement.Intent == PlacementIntent.Recovery ? _player.CaptureKeeper() : snapshot.Keeper;
        if (placement.RestoresKeeperCheckpoint && _keeperRestore == null)
        {
            // Separate the cold equipment preparation from world changes while the eyes are closed.
            _keeperRestore = new(Engine.GetProcessFrames(), _player.PrepareKeeper(keeperState));
            _loadingSeconds = 0f;
            return;
        }
        using var keeper = placement.RestoresKeeperCheckpoint ? _keeperRestore.Equipment : _player.PrepareKeeper(keeperState);
        _keeperRestore = null;
        CommitPlacement(placement, hull, feet, keeper);
    }

    private void DiscardKeeperRestore()
    {
        _keeperRestore?.Equipment?.Dispose();
        _keeperRestore = null;
    }

    private bool HasDeckStandingRoom(Transform3D hull, Vector3 feet)
    {
        // The clearance query includes the hull. Keep the departure's mooring and velocities until landing succeeds.
        var previous = _boat.GlobalTransform;
        _boat.GlobalTransform = hull;
        _boat.ForceUpdateTransform();
        try { return _player.HasStandingRoom(feet); }
        finally
        {
            _boat.GlobalTransform = previous;
            _boat.ForceUpdateTransform();
        }
    }

    private void CommitPlacement(Placement placement, Transform3D hull, Vector3 feet, PatrolBoxSalvage.RestorePlan keeper)
    {
        var snapshot = placement.Snapshot;
        if (placement.Intent != PlacementIntent.Recovery)
        {
            _station.Coast?.Soundscape?.ClearPendingThunder();
            RestoreEnvironment(snapshot);
            _investigation.Restore(snapshot.Journal?.Restore() ?? []);
        }
        ReleaseDepartureHull();
        ReturnBoatHook();
        RestoreBoat(snapshot.Boat, hull);
        RestoreOffshore(snapshot.Offshore);
        ResetWhirlpools();
        ResetDynamics();
        _boat.RestoreOffshoreCondition(snapshot.Boat.HullCondition ?? snapshot.Offshore?.BoatCondition ??
            SurveyBoat.MaximumHullCondition, snapshot.Offshore?.PropellerFouling ?? 0f);
        RestorePlayer(snapshot.Player, feet, snapshot.Boat.Yaw);
        keeper?.Apply();
        if (placement.Intent != PlacementIntent.Recovery)
        {
            if (placement.RestoresKeeperCheckpoint) _player.Vitals.Restore(KeeperVitals.FullHealth);
            else _player.Vitals.Restore(snapshot.Player.Health ?? KeeperVitals.FullHealth,
                snapshot.Player.KeeperSecondsSinceDamage ?? 0f);
        }
        if (placement.RestoresKeeperCheckpoint && snapshot.Supplies != null)
            RestoreCheckpointSupplies(snapshot.Supplies);
        if (placement.Intent != PlacementIntent.Recovery)
        {
            var evacuation = ExtractEvacuationResumeState(snapshot);
            LastRestoredEvacuationState = evacuation;
            SavedStateRestored?.Invoke(evacuation);
        }
        RestoreTunedBeacon(snapshot.Boat.Equipment?.TunedBeaconId);
        if (placement.Intent != PlacementIntent.Resume && placement.Intent != PlacementIntent.EvacuationColdOpen)
            _offshoreOpening?.Arrive(Xz(snapshot.Player.Position));
        FinishPlacement(placement);
    }

    private static EvacuationResumeState? ExtractEvacuationResumeState(VoyageSnapshot snapshot) =>
        snapshot.EvacuationLanternClutchEngaged.HasValue || snapshot.EvacuationEmergencyBreakerClosed.HasValue ||
        snapshot.EvacuationElapsedSeconds.HasValue
            ? new(snapshot.EvacuationLanternClutchEngaged == true, snapshot.EvacuationEmergencyBreakerClosed == true,
                snapshot.EvacuationElapsedSeconds ?? 0d)
            : null;

    private void FinishPlacement(Placement placement)
    {
        RestoredSavedLanding = placement.Intent == PlacementIntent.Resume;
        // Older saves have no opening state. Keep their settled equipment and voyage at a safe berth.
        if (placement.Intent != PlacementIntent.EvacuationColdOpen)
            _keeperCheckpoint ??= new(AtSafeBerth(CreateSnapshot()));
        _pending = null;
        _approachBlock = default;
        _loadingSeconds = 0f;
        ApplyPlayerControl();
        _submersion.CameraRelocated(_player.Lens);
        if (placement.RestoresKeeperCheckpoint || placement.Intent == PlacementIntent.EvacuationColdOpen) return;
        NotifyPlayer(UiText.Label(placement.Intent switch
        {
            PlacementIntent.Recovery => "UI_VOYAGE_BERTH_RETURNED",
            PlacementIntent.ResumeAtBerth => "UI_VOYAGE_BERTH_RESUMED",
            _ when placement.Source == VoyageSaveSource.Backup => "UI_VOYAGE_RESUMED_BACKUP",
            _ => "UI_VOYAGE_RESUMED",
        }));
    }

    private void HandleBlockedPlacement(Placement placement)
    {
        switch (placement.Intent)
        {
            case PlacementIntent.Resume:
                GD.PushWarning("The saved player or hull position is obstructed. Resuming the same voyage at its safe berth.");
                PlaceAtSafeBerth(placement);
                break;
            case PlacementIntent.KeeperCheckpoint:
                GD.PushWarning("The keeper checkpoint is obstructed. Restoring its voyage at the safe berth.");
                PlaceAtSafeBerth(placement);
                break;
            case PlacementIntent.ResumeAtBerth:
            case PlacementIntent.KeeperCheckpointAtBerth:
                _loadingSeconds = RestoreWarningSeconds;
                break;
            case PlacementIntent.Recovery:
                AbortManualRecovery();
                NotifyPlayer(UiText.Label("UI_VOYAGE_BERTH_CLEAR_OBSTRUCTION"));
                break;
        }
    }

    private void RestoreEnvironment(VoyageSnapshot snapshot)
    {
        var environment = snapshot.Environment;
        var preset = (WeatherPreset)environment.WeatherPreset;
        if (snapshot.FormalWeatherResume is { } formal) _station.Ocean.RestoreFormalResume(formal);
        else if (snapshot.Player.Health.HasValue || _station.Ocean.Preset != preset) _station.SetWeatherPreset(preset);
        IslandTime? story = environment.StoryTime is { } time
            ? new(time.MinuteOfDay / IslandClock.MinutesPerHour, time.LunarPhase) : null;
        _station.Clock.RestoreVoyageClock(environment.MinuteOfDay / IslandClock.MinutesPerHour, environment.PlaybackSeconds, story);
        _station.Ocean.RefreshBaselineEscalation();
        Sea.RestoreVoyageWaveTime(environment.WaveSeconds);
        _obstacleEffects.SeekWaveTime();
        Sea.RestoreVoyageHills(environment.OceanHills);
        _station.Ocean.RestoreCloudWall(environment.CloudWall);
        _station.Ocean.RestoreVoyageWeatherAppearance(environment);
        _station.MagneticField.RestorePersistentStoryOverrides(environment.MagneticOverrides);
    }

    private Transform3D FindBoatLanding(VoyageBoatState state)
    {
        var chart = VoyageOpeningPlan.ChartHullLanding(_chart, state);
        return new(chart.Basis, _frame.LocalPosition(chart.Origin));
    }

    private void RestoreBoat(VoyageBoatState state, Transform3D hull)
    {
        RestoreBoatEquipment(state.Equipment ?? VoyageBoatEquipmentState.Default);
        _boat.RestoreHazardFault(state.Propulsion?.Resolve() ?? default);
        bool anchored = state.Mooring == VoyageSaveMooring.Anchored;
        var anchor = anchored ? new Vector2((float)(state.AnchorX - _frame.Origin.X),
            (float)(state.AnchorZ - _frame.Origin.Y)) : Vector2.Zero;
        var velocity = state.Velocity;
        var spin = state.Motion?.AngularVelocity ?? default;
        _boat.PlaceHull(hull, new(velocity.X, state.Motion == null ? 0f : velocity.Y, velocity.Z), new(spin.X, spin.Y, spin.Z),
            anchored ? BoatMooring.Anchored : BoatMooring.Free, anchor, state.AnchorLength);
        if (!anchored && state.Motion != null) _boat.RestoreCruisingState();
        ResetWindlass();
    }

    private void RestorePlayer(VoyagePlayerState state, Vector3 feet, float savedHullYaw)
    {
        // Placement samples the water immediately, before the next camera update can move the mesh.
        Sea.CenterVoyageGridAt(Xz(state.Driving ? _boat.Seat.GlobalPosition : feet));
        if (state.Driving)
        {
            _player.TakeHelm(_boat.Seat, state.Yaw, state.Pitch);
            return;
        }
        float yaw = state.Yaw;
        var velocity = new Vector3(state.Velocity.X, state.Velocity.Y, state.Velocity.Z);
        if (state.DeckFeet != null)
        {
            float turn = Mathf.AngleDifference(savedHullYaw, _boat.GlobalRotation.Y);
            yaw += turn;
            velocity = velocity.Rotated(Vector3.Up, turn);
        }
        _player.PlaceVoyager(feet, yaw, state.Pitch, velocity);
    }

    private void RestoreCheckpointSupplies(VoyageSupplyState state)
    {
        var before = Supplies.Capture();
        Supplies.Restore(state);
        foreach (var crate in _supplyCrates.Values)
        {
            if (crate.IsQueuedForDeletion()) continue;
            before.Boxes.TryGetValue(crate.SourceId, out var previous);
            state.Boxes.TryGetValue(crate.SourceId, out var restored);
            if (previous == restored) continue;
            crate.Unbind();
            crate.Bind(Supplies, _supplyTimbers, _station.Audio);
        }
    }

    private VoyageSavePosition SavePosition(Vector3 local)
    {
        var position = _frame.ChartPosition(local);
        return new(position.X, position.Y, position.Z);
    }

    private Vector3 Local(VoyageSavePosition position) => _frame.LocalPosition(new VoyagePosition(position.X, position.Y, position.Z));
    internal VoyageSavePosition SaveSalvagePosition(Vector3 local) => SavePosition(local);
    internal Vector3 LocalSalvagePosition(VoyageSavePosition position) => Local(position);
    private static Vector2 Xz(VoyageSavePosition position) => new((float)position.X, (float)position.Z);

}
