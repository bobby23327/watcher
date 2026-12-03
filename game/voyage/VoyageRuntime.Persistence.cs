using Godot;
using System;
using System.IO;
using Watcher.Domain.Environment;
using Watcher.Domain.Investigation;
using Watcher.Domain.Keeper;

internal sealed partial class VoyageRuntime
{
    private const float RestoreWarningSeconds = 8f;
    private VoyageStorage _storage;
    private InvestigationJournal _investigation;
    private enum PlacementIntent { Resume, ResumeAtBerth, Recovery, KeeperCheckpoint, KeeperCheckpointAtBerth }
    private enum SavePayment { Free, Card }
    internal enum SaveOutcome { Saved, AwaitingPlacement, NoCards, FutureVersion, Oversized, Failed }
    private sealed record Placement(VoyageSnapshot Snapshot, PlacementIntent Intent, VoyageSaveSource? Source = null)
    {
        internal bool RestoresKeeperCheckpoint => Intent is PlacementIntent.KeeperCheckpoint or PlacementIntent.KeeperCheckpointAtBerth;
    }
    private sealed record KeeperRestorePreparation(ulong ProcessFrame, PatrolBoxSalvage.RestorePlan Equipment);
    private readonly record struct HullMotion(Vector3 Linear, Vector3 Angular, bool Frozen);
    private Placement _pending;
    private KeeperRestorePreparation _keeperRestore;
    private VoyageKeeperCheckpoint _keeperCheckpoint;
    private HullMotion? _departureMotion;
    private float _loadingSeconds;
    private bool _openingAtDefaultQuay;
    private VoyageBerth _lastBerth;
    private string _tiedBerth;
    internal SupplyInventory Supplies { get; private set; }
    internal bool IsSavePending => _pending != null || _player.PresentingBoatTransfer || _player.Vitals.Health <= 0f;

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

    private void OpenSavedVoyage(VoyageLoadResult result)
    {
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

    private void RestoreOpenWaterVoyage(VoyageSavePosition position)
    {
        // This saved helm is clear of shore contacts, so it can be restored before the first gameplay draw.
        RebaseNear(Local(position));
        CompletePlacement();
        Sea.SetVoyageHelm(true);
        _stationDetail.Update(Xz(position), atHelm: true);
        _station.Ocean.PrepareVoyageView(_player.Lens);
        if (_boatVisuals) PresentBoatLighting(_boat.GlobalPosition.DistanceSquaredTo(_player.GlobalPosition));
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

    internal SaveOutcome SaveForExit() => SaveVoyage(SavePayment.Free);

    private SaveOutcome SaveVoyage(SavePayment payment)
    {
        if (IsSavePending) return SaveOutcome.AwaitingPlacement;
        try
        {
            if (payment == SavePayment.Card)
                return Supplies.TrySaveWithCard(supplies => WriteVoyage(supplies, payment)) ? SaveOutcome.Saved : SaveOutcome.NoCards;
            Supplies.SaveWithoutCard(supplies => WriteVoyage(supplies, payment));
            return SaveOutcome.Saved;
        }
        catch (VoyageProtectedSaveException failure)
        {
            GD.PushWarning($"Voyage save was preserved: {failure.Message}");
            return ProtectedSaveOutcome(failure.Status);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            GD.PushWarning($"Cannot save the voyage: {failure.Message}");
            return SaveOutcome.Failed;
        }
    }

    private void WriteVoyage(VoyageSupplyState supplies, SavePayment payment)
    {
        var snapshot = CreateSnapshot(supplies);
        var checkpoint = RequireKeeperCheckpoint();
        _keeperCheckpoint = payment == SavePayment.Card
            ? _storage.SavePunch(snapshot, checkpoint)
            : _storage.SaveResume(snapshot, checkpoint);
    }

    private VoyageKeeperCheckpoint RequireKeeperCheckpoint() => _keeperCheckpoint ??
        throw new InvalidOperationException("The voyage has no opening or punched keeper checkpoint.");

    internal void RestoreKeeperCheckpoint()
    {
        if (_pending != null) throw new InvalidOperationException("The voyage already has a pending placement.");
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

    private VoyageSnapshot CreateSnapshot(VoyageSupplyState supplies = null)
    {
        var offshore = CaptureOffshore();
        return new(CapturePlayer(), CaptureBoat(), _lastBerth.Id, CaptureEnvironment(offshore?.WeatherResume),
            VoyageJournalState.Capture(_investigation), offshore, _player.CaptureKeeper(), supplies ?? Supplies.Capture());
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
            new(velocity.X, velocity.Y, velocity.Z), piloting, deckFeet, _player.Vitals.Health);
    }

    private VoyageBoatState CaptureBoat()
    {
        var rotation = _boat.GlobalBasis.Orthonormalized().GetEuler();
        var velocity = _boat.LinearVelocity;
        var motion = CaptureHullMotion(rotation);
        var tether = TiedBuoyId == null ? null : new VoyageBuoyMooringState(_chart.BuoyLayout.Revision, TiedBuoyId, _boat.BuoyRopeLength);
        var anchor = tether == null ? _frame.ChartPosition(new Vector3(_boat.AnchorXZ.X, 0f, _boat.AnchorXZ.Y)) : default;
        return new(SavePosition(_boat.GlobalPosition), rotation.Y, new(velocity.X, motion == null ? 0f : velocity.Y, velocity.Z),
            ToSaveMooring(_boat.Mooring), anchor.X, anchor.Z, _boat.AnchorLength, _tiedBerth, motion, tether, CaptureBoatEquipment(),
            VoyagePropulsionState.Capture(_boat.HazardFault));
    }

    private VoyageHullMotionState CaptureHullMotion(Vector3 rotation)
    {
        if (_boat.Mooring == BoatMooring.Tied) return null;
        var spin = _boat.AngularVelocity;
        if (_boat.Mooring != BoatMooring.TiedToBuoy && Mathf.IsZeroApprox(rotation.X) &&
            Mathf.IsZeroApprox(rotation.Z) && spin.IsZeroApprox() &&
            Mathf.IsZeroApprox(_boat.LinearVelocity.Y)) return null;
        return new(rotation.X, rotation.Z, new(spin.X, spin.Y, spin.Z));
    }

    private VoyageEnvironmentState CaptureEnvironment(OffshoreWeatherResume offshoreWeather)
    {
        var clock = _station.Clock;
        var continuation = clock.CaptureStoryContinuation();
        var story = continuation is { } time
            ? new VoyageStoryTimeState(time.Hour * IslandClock.MinutesPerHour, time.LunarPhase) : null;
        var weather = offshoreWeather ?? _station.Ocean.CaptureFormalResume();
        return new(clock.Hour * IslandClock.MinutesPerHour, (int)_station.Ocean.Preset,
            clock.PlaybackSeconds, Sea.VoyageWaveTime, story, _station.Ocean.CaptureCloudWall(), Sea.CaptureVoyageHills(), weather);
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
        reason = _obstacleStreaming.BlockedReason(PlacementHullPoint(snapshot), requireVisual: false);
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
        var origin = _frame.ChartPoint(Xz(_player.GlobalPosition));
        StreamVoyageGeometry(origin, origin, WantsHorizon(origin, _player.GlobalPosition.Y));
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
        var berth = VoyageSnapshotValidation.RequireBerth(_chart, snapshot.LastSafeBerthId, "safe berth");
        return snapshot with
        {
            Player = WatchCoastMigration.OnDock(berth) with { Health = snapshot.Player.Health },
            Boat = WatchCoastMigration.TiedBoat(berth, snapshot.Boat.Equipment),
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

    private bool AdvancePlacement(float delta)
    {
        if (_pending == null) return false;
        if (_keeperRestore?.ProcessFrame == Engine.GetProcessFrames()) return true;
        var target = PlacementFocus(_pending.Snapshot);
        var chartTarget = _frame.ChartPosition(target);
        var focus = _frame.ChartPoint(Xz(target));
        RebaseNear(target);
        var feet = _frame.LocalPosition(chartTarget);
        var hull = PlacementHullPoint(_pending.Snapshot);
        StreamVoyageGeometry(focus, hull, WantsHorizon(focus, feet.Y));
        if (_station.CanApproach(feet) && RequiredVoyageGeometry(focus) && _obstacleStreaming.RequiredReady(hull, requireVisual: false))
        {
            CompletePlacement();
            return true;
        }
        _loadingSeconds += delta;
        return true;
    }

    private Vector3 PlacementFocus(VoyageSnapshot snapshot) =>
        VoyageOpeningPlan.LandingFocus(snapshot.Player, FindBoatLanding(snapshot.Boat), Local(snapshot.Player.Position));

    private Vector2 PlacementHullPoint(VoyageSnapshot snapshot) =>
        _frame.ChartPoint(Xz(FindBoatLanding(snapshot.Boat).Origin));

    private void CompletePlacement()
    {
        var placement = _pending;
        var snapshot = placement.Snapshot;
        var hull = FindBoatLanding(snapshot.Boat);
        var deckFeet = snapshot.Player.DeckFeet;
        var feet = deckFeet is { } deck ? hull * deck.LocalPosition : Local(snapshot.Player.Position);
        bool hasRoom = snapshot.Player.Driving
            || (deckFeet.HasValue ? HasDeckStandingRoom(hull, feet) : _player.HasStandingRoom(feet));
        if (!hasRoom || SavedHullBlocked(snapshot.Boat, hull))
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
            RestoreEnvironment(snapshot);
            _investigation.Restore(snapshot.Journal?.Restore() ?? []);
        }
        ReleaseDepartureHull();
        ReturnBoatHook();
        RestoreBoat(snapshot.Boat, hull);
        RestoreOffshore(snapshot.Offshore);
        RestorePlayer(snapshot.Player, feet, snapshot.Boat.Yaw);
        keeper?.Apply();
        if (placement.Intent != PlacementIntent.Recovery)
            _player.Vitals.Restore(snapshot.Player.Health ?? KeeperVitals.FullHealth);
        if (placement.RestoresKeeperCheckpoint) RestoreCheckpointSupplies(snapshot.Supplies);
        if (placement.Intent != PlacementIntent.Resume) _offshoreOpening?.Arrive(Xz(snapshot.Player.Position));
        FinishPlacement(placement);
    }

    private void FinishPlacement(Placement placement)
    {
        var snapshot = placement.Snapshot;
        _lastBerth = VoyageSnapshotValidation.RequireBerth(_chart, snapshot.LastSafeBerthId, "safe berth");
        RestoredSavedLanding = placement.Intent == PlacementIntent.Resume;
        // Older saves have no opening state. Keep their settled equipment and voyage at a safe berth.
        _keeperCheckpoint ??= new(AtSafeBerth(CreateSnapshot()));
        _pending = null;
        _approachBlock = default;
        _loadingSeconds = 0f;
        ApplyPlayerControl();
        _submersion.CameraRelocated(_player.Lens);
        if (placement.RestoresKeeperCheckpoint) return;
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
                GD.PushWarning("The saved player position is obstructed. Resuming the same voyage at its safe berth.");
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
        Sea.RestoreVoyageWaveTime(environment.WaveSeconds);
        _obstacleEffects.SeekWaveTime();
        Sea.RestoreVoyageHills(environment.OceanHills);
        _station.Ocean.RestoreCloudWall(environment.CloudWall);
    }

    private Transform3D FindBoatLanding(VoyageBoatState state)
    {
        var chart = VoyageOpeningPlan.ChartHullLanding(_chart, state);
        return new(chart.Basis, _frame.LocalPosition(chart.Origin));
    }

    private void RestoreBoat(VoyageBoatState state, Transform3D hull)
    {
        _tiedBerth = state.TiedBerthId;
        RestoreBoatEquipment(state.Equipment ?? VoyageBoatEquipmentState.Default);
        _boat.RestoreHazardFault(state.Propulsion?.Resolve() ?? default);
        if (state.Mooring == VoyageSaveMooring.Tied)
        {
            _boat.PlaceHull(hull, Vector3.Zero, Vector3.Zero, BoatMooring.Tied, Xz(hull.Origin), 0f);
            return;
        }
        var anchor = new Vector2((float)(state.AnchorX - _frame.Origin.X), (float)(state.AnchorZ - _frame.Origin.Y));
        var velocity = state.Velocity;
        var spin = state.Motion?.AngularVelocity ?? default;
        _boat.PlaceHull(hull, new(velocity.X, state.Motion == null ? 0f : velocity.Y, velocity.Z), new(spin.X, spin.Y, spin.Z),
            FromSaveMooring(state.Mooring), anchor, state.AnchorLength);
        if (state.BuoyMooring is { } tether)
        {
            _buoys.SeekMooring(tether.BuoyId);
            _boat.TieToBuoy(tether.BuoyId, tether.RopeLength);
        }
        else if (state.Motion != null && state.Mooring == VoyageSaveMooring.Free) _boat.RestoreCruisingState();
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

    private static VoyageSaveMooring ToSaveMooring(BoatMooring mooring) => mooring switch
    {
        BoatMooring.Free => VoyageSaveMooring.Free,
        BoatMooring.Anchored => VoyageSaveMooring.Anchored,
        BoatMooring.Tied => VoyageSaveMooring.Tied,
        BoatMooring.TiedToBuoy => VoyageSaveMooring.TiedToBuoy,
        _ => throw new ArgumentOutOfRangeException(nameof(mooring)),
    };

    private static BoatMooring FromSaveMooring(VoyageSaveMooring mooring) => mooring switch
    {
        VoyageSaveMooring.Free or VoyageSaveMooring.TiedToBuoy => BoatMooring.Free,
        VoyageSaveMooring.Anchored => BoatMooring.Anchored,
        VoyageSaveMooring.Tied => BoatMooring.Tied,
        _ => throw new ArgumentOutOfRangeException(nameof(mooring)),
    };
}
