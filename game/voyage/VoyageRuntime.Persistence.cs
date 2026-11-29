using Godot;
using System;
using System.IO;
using Watcher.Domain.Environment;
using Watcher.Domain.Investigation;

internal sealed partial class VoyageRuntime
{
    private const float RestoreWarningSeconds = 8f;
    private VoyageStorage _storage;
    private InvestigationJournal _investigation;
    private enum PlacementIntent { Resume, ResumeAtBerth, Recovery }
    private enum SaveOutcome { Saved, AwaitingPlacement, ProtectedSave, Failed }
    private sealed record Placement(VoyageSnapshot Snapshot, PlacementIntent Intent, VoyageSaveSource? Source = null);
    private readonly record struct HullMotion(Vector3 Linear, Vector3 Angular, bool Frozen);
    private Placement _pending;
    private HullMotion? _departureMotion;
    private float _loadingSeconds;
    private VoyageBerth _lastBerth;
    private string _tiedBerth;

    private bool CanResumeAtSea(VoyageLoadResult saved)
    {
        if (!_harbourFirst || !saved.HasSnapshot) return false;
        var snapshot = saved.Snapshot;
        return snapshot.Player.Driving && snapshot.Boat.Mooring != VoyageSaveMooring.Tied &&
            CanEnterVoyage(Xz(snapshot.Player.Position)) && CanEnterVoyage(Xz(snapshot.Boat.Position));
    }

    private void OpenSavedVoyage(VoyageLoadResult result)
    {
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
            : "无法读取航程存档，已从主岛开始");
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

    internal bool SaveNow() => SaveVoyage() == SaveOutcome.Saved;

    private SaveOutcome SaveVoyage()
    {
        if (_pending != null)
        {
            NotifyPlayer("航程恢复后可保存");
            return SaveOutcome.AwaitingPlacement;
        }
        try
        {
            _storage.Save(CreateSnapshot());
            NotifyPlayer("航程已保存");
            return SaveOutcome.Saved;
        }
        catch (VoyageProtectedSaveException failure)
        {
            GD.PushWarning($"Voyage save was preserved: {failure.Message}");
            NotifyPlayer(ProtectedSaveNotice(failure.Status));
            return SaveOutcome.ProtectedSave;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            GD.PushWarning($"Cannot save the voyage: {failure.Message}");
            NotifyPlayer("航程保存失败");
            return SaveOutcome.Failed;
        }
    }

    private void CloseWithSave()
    {
        if (_pending != null || SaveVoyage() is SaveOutcome.Saved or SaveOutcome.ProtectedSave)
            GetTree().Quit();
    }

    private static string ProtectedSaveNotice(VoyageLoadStatus status) => status switch
    {
        VoyageLoadStatus.FutureVersion => "航程存档来自更高版本，原文件已保留",
        VoyageLoadStatus.OversizedUnknownVersion => "航程存档超过读取上限，原文件已保留",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    private VoyageSnapshot CreateSnapshot()
    {
        var playerVelocity = _player.Piloting || _player.IsDebugFlying ? Vector3.Zero : _player.Velocity;
        var player = new VoyagePlayerState(SavePosition(_player.GlobalPosition), _player.VoyageYaw,
            _player.VoyagePitch, new(playerVelocity.X, playerVelocity.Y, playerVelocity.Z), _player.Piloting);
        return new(player, CaptureBoat(), _lastBerth.Id, CaptureEnvironment(), VoyageJournalState.Capture(_investigation));
    }

    private VoyageBoatState CaptureBoat()
    {
        var rotation = _boat.GlobalBasis.Orthonormalized().GetEuler();
        var velocity = _boat.LinearVelocity;
        var motion = CaptureHullMotion(rotation);
        var tether = TiedBuoyId == null ? null : new VoyageBuoyMooringState(_chart.BuoyLayout.Revision, TiedBuoyId, _boat.BuoyRopeLength);
        var anchor = tether == null ? _frame.ChartPosition(new Vector3(_boat.AnchorXZ.X, 0f, _boat.AnchorXZ.Y)) : default;
        return new(SavePosition(_boat.GlobalPosition), rotation.Y, new(velocity.X, motion == null ? 0f : velocity.Y, velocity.Z),
            ToSaveMooring(_boat.Mooring), anchor.X, anchor.Z, _boat.AnchorLength, _tiedBerth, motion, tether,
            VoyagePropulsionState.Capture(_boat.HazardFault));
    }

    private VoyageHullMotionState CaptureHullMotion(Vector3 rotation)
    {
        bool faultMotion = _boat.Mooring != BoatMooring.Tied && _boat.HazardFault.Stage != VoyageBoatFaultStage.Ready;
        if (_boat.Mooring != BoatMooring.TiedToBuoy && !faultMotion && !HasHillMotion(rotation)) return null;
        var spin = _boat.AngularVelocity;
        return new(rotation.X, rotation.Z, new(spin.X, spin.Y, spin.Z));
    }

    private bool HasHillMotion(Vector3 rotation)
    {
        if (_boat.Mooring == BoatMooring.Tied || !Sea.HillSurfaceActive) return false;
        // A low, level background far between hill trains keeps the legacy open-water save representation.
        const float MinHillHeightM = 0.25f;
        float minGrade = Mathf.Tan(Mathf.DegToRad(0.5f));
        var field = Sea.SampleMacroHeightAndGradient(Xz(_boat.GlobalPosition));
        if (Mathf.Abs(field.X) < MinHillHeightM && field.Y * field.Y + field.Z * field.Z < minGrade * minGrade) return false;
        return !Mathf.IsZeroApprox(rotation.X) || !Mathf.IsZeroApprox(rotation.Z) ||
            !_boat.AngularVelocity.IsZeroApprox() || !Mathf.IsZeroApprox(_boat.LinearVelocity.Y);
    }

    private VoyageEnvironmentState CaptureEnvironment()
    {
        var clock = _station.Clock;
        var continuation = clock.CaptureStoryContinuation();
        var story = continuation is { } time
            ? new VoyageStoryTimeState(time.Hour * IslandClock.MinutesPerHour, time.LunarPhase) : null;
        return new(clock.Hour * IslandClock.MinutesPerHour, (int)_station.Ocean.Preset,
            clock.PlaybackSeconds, Sea.VoyageWaveSeconds, story, _station.Ocean.CaptureCloudWall(), Sea.CaptureVoyageHills());
    }

    internal void RecoverToBerth()
    {
        PlaceAtSafeBerth(_pending ?? new(CreateSnapshot(), PlacementIntent.Recovery));
    }

    internal void RequestBerthFromMenu()
    {
        _stream.Retry();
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
        NotifyPlayer($"{reason}  ·  可在菜单重试返回安全泊位");
        return true;
    }

    private string PlacementBlockReason()
    {
        var target = _pending.Snapshot.Player.Position;
        if (!_station.CanApproach(Local(target))) return "正在载入巡视区域…";
        string reason = GeometryBlockReason(Xz(target));
        return string.IsNullOrWhiteSpace(reason) ? "安全泊位的落脚处受阻" : reason;
    }

    internal void CancelMenuRecovery()
    {
        if (_pending == null) return;
        bool cancelled = AbortManualRecovery();
        NotifyPlayer(cancelled ? "已取消返回安全泊位" : "已暂停续航，存档仍在等待落位");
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
        var snapshot = placement.Snapshot;
        var berth = VoyageSnapshotValidation.RequireBerth(_chart, snapshot.LastSafeBerthId, "safe berth");
        var docked = snapshot with { Player = WatchCoastMigration.OnDock(berth), Boat = WatchCoastMigration.TiedBoat(berth) };
        var intent = placement.Intent == PlacementIntent.Recovery ? PlacementIntent.Recovery : PlacementIntent.ResumeAtBerth;
        BeginPlacement(placement with { Snapshot = docked, Intent = intent });
    }

    private void BeginPlacement(Placement placement)
    {
        CancelBoatHookAttempt();
        _pending = placement;
        _loadingSeconds = 0f;
        ApplyPlayerControl();
    }

    private bool AdvancePlacement(float delta)
    {
        if (_pending == null) return false;
        var target = _pending.Snapshot.Player.Position;
        RebaseNear(Local(target));
        var feet = Local(target);
        var focus = Xz(target);
        var hull = Xz(_pending.Snapshot.Boat.Position);
        StreamVoyageGeometry(focus, hull, WantsHorizon(focus, feet.Y));
        if (_station.CanApproach(feet) && RequiredVoyageGeometry(focus) && _obstacleStreaming.RequiredReady(hull, requireVisual: false))
        {
            CompletePlacement();
            return true;
        }
        _loadingSeconds += delta;
        return true;
    }

    private void CompletePlacement()
    {
        var placement = _pending;
        var snapshot = placement.Snapshot;
        var feet = Local(snapshot.Player.Position);
        if ((!snapshot.Player.Driving && !_player.HasStandingRoom(feet)) || SavedHullBlocked(snapshot.Boat))
        {
            HandleBlockedPlacement(placement);
            return;
        }
        if (placement.Intent != PlacementIntent.Recovery)
        {
            RestoreEnvironment(snapshot.Environment);
            _investigation.Restore(snapshot.Journal?.Restore() ?? []);
        }
        ReleaseDepartureHull();
        ReturnBoatHook();
        RestoreBoat(snapshot.Boat);
        RestorePlayer(snapshot.Player, feet);
        if (placement.Intent != PlacementIntent.Resume) _offshoreOpening?.Arrive(Xz(snapshot.Player.Position));
        _lastBerth = VoyageSnapshotValidation.RequireBerth(_chart, snapshot.LastSafeBerthId, "safe berth");
        _pending = null;
        _waitingForShore = false;
        _loadingSeconds = 0f;
        ApplyPlayerControl();
        _submersion.CameraRelocated(_player.Lens);
        NotifyPlayer(placement.Intent switch
        {
            PlacementIntent.Recovery => "已返回安全泊位",
            PlacementIntent.ResumeAtBerth => "已在安全泊位继续航程",
            _ when placement.Source == VoyageSaveSource.Backup => "已读取上一份有效的航程存档",
            _ => "航程已继续",
        });
    }

    private void HandleBlockedPlacement(Placement placement)
    {
        const string BlockedBerth = "安全泊位的落脚处受阻，请移开障碍后重试";
        switch (placement.Intent)
        {
            case PlacementIntent.Resume:
                GD.PushWarning("The saved player position is obstructed. Resuming the same voyage at its safe berth.");
                PlaceAtSafeBerth(placement);
                break;
            case PlacementIntent.ResumeAtBerth:
                _loadingSeconds = RestoreWarningSeconds;
                break;
            case PlacementIntent.Recovery:
                AbortManualRecovery();
                NotifyPlayer(BlockedBerth);
                break;
        }
    }

    private void RestoreEnvironment(VoyageEnvironmentState environment)
    {
        var preset = (WeatherPreset)environment.WeatherPreset;
        if (_station.Ocean.Preset != preset) _station.SetWeatherPreset(preset);
        IslandTime? story = environment.StoryTime is { } time
            ? new(time.MinuteOfDay / IslandClock.MinutesPerHour, time.LunarPhase) : null;
        _station.Clock.RestoreVoyageClock(environment.MinuteOfDay / IslandClock.MinutesPerHour, environment.PlaybackSeconds, story);
        Sea.RestoreVoyageWaveTime(environment.WaveSeconds);
        _obstacleEffects.SeekWaveTime();
        Sea.RestoreVoyageHills(environment.OceanHills);
        _station.Ocean.RestoreCloudWall(environment.CloudWall);
    }

    private void RestoreBoat(VoyageBoatState state)
    {
        _boat.RestoreHazardFault(state.Propulsion?.Resolve() ?? default);
        _tiedBerth = state.TiedBerthId;
        if (state.Mooring == VoyageSaveMooring.Tied)
        {
            var berth = VoyageSnapshotValidation.RequireBerth(_chart, _tiedBerth, "tied berth");
            _boat.Tie(_frame.LocalPosition(berth.Boat), berth.Yaw);
            return;
        }
        var anchor = new Vector2((float)(state.AnchorX - _frame.Origin.X), (float)(state.AnchorZ - _frame.Origin.Y));
        Vector3 position = Local(state.Position);
        Vector2 safe = _boundary.Constrain(Xz(state.Position), BoundaryFallbackInset);
        position.X = safe.X - _frame.Origin.X;
        position.Z = safe.Y - _frame.Origin.Y;
        if (state.Motion is { } motion)
        {
            var basis = Basis.FromEuler(new(motion.Pitch, state.Yaw, motion.Roll));
            var spin = motion.AngularVelocity;
            _boat.PlaceHull(new(basis, position), new(state.Velocity.X, state.Velocity.Y, state.Velocity.Z),
                new(spin.X, spin.Y, spin.Z), FromSaveMooring(state.Mooring), anchor, state.AnchorLength);
        }
        else _boat.Place(position, state.Yaw, new(state.Velocity.X, state.Velocity.Z),
            FromSaveMooring(state.Mooring), anchor, state.AnchorLength);
        if (state.BuoyMooring is { } tether)
        {
            _buoys.SeekMooring(tether.BuoyId);
            _boat.TieToBuoy(tether.BuoyId, tether.RopeLength);
        }
    }

    private void RestorePlayer(VoyagePlayerState state, Vector3 feet)
    {
        // Placement samples the water immediately, before the next camera update can move the mesh.
        Sea.CenterVoyageGridAt(Xz(state.Driving ? _boat.Seat.GlobalPosition : feet));
        if (state.Driving) _player.TakeHelm(_boat.Seat, state.Yaw, state.Pitch);
        else _player.PlaceVoyager(feet, state.Yaw, state.Pitch, new(state.Velocity.X, state.Velocity.Y, state.Velocity.Z));
    }

    private VoyageSavePosition SavePosition(Vector3 local)
    {
        var position = _frame.ChartPosition(local);
        return new(position.X, position.Y, position.Z);
    }

    private Vector3 Local(VoyageSavePosition position) => _frame.LocalPosition(new VoyagePosition(position.X, position.Y, position.Z));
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
