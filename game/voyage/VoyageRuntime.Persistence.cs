using Godot;
using System;
using System.IO;
using Watcher.Domain.Environment;

internal sealed partial class VoyageRuntime
{
    private const float RestoreWarningSeconds = 8f;
    private const float MaximumHelmRestoreDistance = 5f;
    private const float DockSpawnClearance = 0.12f;
    private const double MinutesInDay = IslandClock.HoursPerDay * IslandClock.MinutesPerHour;
    private VoyageStorage _storage;
    private enum PlacementIntent { Resume, Recovery }
    private sealed record Placement(VoyageSnapshot Snapshot, PlacementIntent Intent);
    private Placement _pending;
    private float _loadingSeconds;
    private VoyageBerth _lastBerth;
    private string _tiedBerth;

    private void OpenSavedVoyage()
    {
        var result = _storage.Load();
        if (result.Status == VoyageLoadStatus.Missing) return;
        if (result.HasSnapshot && CanRestore(result.Snapshot))
        {
            TryBerth(result.Snapshot.LastSafeBerthId, out _lastBerth);
            _pending = new(result.Snapshot, PlacementIntent.Resume);
            if (result.Status == VoyageLoadStatus.RecoveredBackup) NotifyPlayer("已读取上一份有效的航程存档");
            return;
        }
        GD.PushWarning($"Voyage save could not be restored. {result.Detail}");
        NotifyPlayer("无法读取航程存档，已从主岛开始");
    }

    private bool CanRestore(VoyageSnapshot snapshot)
    {
        if (!InChart(snapshot.Player.Position) || !InChart(snapshot.Boat.Position)) return false;
        if (!TryBerth(snapshot.LastSafeBerthId, out _)) return false;
        if (!Enum.IsDefined((WeatherPreset)snapshot.Environment.WeatherPreset)) return false;
        if (snapshot.Environment.MinuteOfDay < 0d || snapshot.Environment.MinuteOfDay >= MinutesInDay) return false;
        if (snapshot.Boat.Mooring == VoyageSaveMooring.Tied && !TryBerth(snapshot.Boat.TiedBerthId, out _)) return false;
        if (snapshot.Boat.Mooring == VoyageSaveMooring.Anchored &&
            !InChart(new(snapshot.Boat.AnchorX, 0f, snapshot.Boat.AnchorZ))) return false;
        return !snapshot.Player.Driving || Xz(snapshot.Player.Position).DistanceTo(Xz(snapshot.Boat.Position)) <= MaximumHelmRestoreDistance;
    }

    private bool InChart(VoyageSavePosition position) => _chart.Bounds.HasPoint(Xz(position));

    internal bool SaveNow()
    {
        if (_pending != null) { NotifyPlayer("航程恢复后可保存"); return false; }
        try
        {
            _storage.Save(CreateSnapshot());
            NotifyPlayer("航程已保存");
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Cannot save the voyage: {failure.Message}");
            NotifyPlayer("航程保存失败，请检查存档目录");
            return false;
        }
    }

    private void CloseWithSave()
    {
        if (_pending != null || SaveNow()) GetTree().Quit();
    }

    private VoyageSnapshot CreateSnapshot()
    {
        var playerVelocity = _player.Piloting ? Vector3.Zero : _player.Velocity;
        var player = new VoyagePlayerState(SavePosition(_player.GlobalPosition), _player.VoyageYaw,
            _player.VoyagePitch, new(playerVelocity.X, playerVelocity.Y, playerVelocity.Z), _player.Piloting);
        var velocity = _boat.VelocityXZ;
        var anchor = _frame.ChartPosition(new Vector3(_boat.AnchorXZ.X, 0f, _boat.AnchorXZ.Y));
        var boat = new VoyageBoatState(SavePosition(_boat.GlobalPosition), _boat.GlobalRotation.Y,
            new(velocity.X, 0f, velocity.Y), ToSaveMooring(_boat.Mooring), anchor.X, anchor.Z, _boat.AnchorLength, _tiedBerth);
        return new(player, boat, _lastBerth.Id, CaptureEnvironment());
    }

    private VoyageEnvironmentState CaptureEnvironment()
    {
        var clock = _station.Clock;
        var continuation = clock.CaptureStoryContinuation();
        var story = continuation is { } time
            ? new VoyageStoryTimeState(time.Hour * IslandClock.MinutesPerHour, time.LunarPhase) : null;
        return new(clock.Hour * IslandClock.MinutesPerHour, (int)_station.Ocean.Preset,
            clock.PlaybackSeconds, Sea.VoyageWaveSeconds, story);
    }

    internal void RecoverToBerth()
    {
        VoyageSnapshot current = CreateSnapshot();
        var berth = _lastBerth;
        var player = new VoyagePlayerState(AtChart(berth.Land + Vector3.Up * DockSpawnClearance), berth.Yaw, 0f, default, false);
        var boat = new VoyageBoatState(AtChart(berth.Boat), berth.Yaw, default, VoyageSaveMooring.Tied,
            berth.Boat.X, berth.Boat.Z, 0f, berth.Id);
        _pending = new(current with { Player = player, Boat = boat }, PlacementIntent.Recovery);
        _loadingSeconds = 0f;
        ApplyPlayerControl();
    }

    private bool AdvancePlacement(float delta)
    {
        if (_pending == null) return false;
        var target = _pending.Snapshot.Player.Position;
        RebaseNear(Local(target));
        var focus = Xz(target);
        _stream.Tick(focus, focus);
        if (_stream.RequiredReady(focus))
        {
            CompletePlacement();
            return true;
        }
        _loadingSeconds += delta;
        _hint.Text = _loadingSeconds < RestoreWarningSeconds ? "正在准备续航区域…" : "区域未就绪  ·  E 重试  ·  Esc 返回安全泊位";
        return true;
    }

    private void CompletePlacement()
    {
        var placement = _pending;
        var snapshot = placement.Snapshot;
        var feet = Local(snapshot.Player.Position);
        if (!snapshot.Player.Driving && !_player.HasStandingRoom(feet))
        {
            HandleBlockedPlacement(placement.Intent);
            return;
        }
        if (placement.Intent == PlacementIntent.Resume) RestoreEnvironment(snapshot.Environment);
        RestoreBoat(snapshot.Boat);
        RestorePlayer(snapshot.Player, feet);
        _pending = null;
        _waitingForShore = false;
        _loadingSeconds = 0f;
        ApplyPlayerControl();
        _submersion.CameraRelocated(_player.Lens);
        _crestSplash.Clear();
        NotifyPlayer(placement.Intent == PlacementIntent.Recovery ? "已返回安全泊位" : "航程已继续");
    }

    private void HandleBlockedPlacement(PlacementIntent intent)
    {
        if (intent == PlacementIntent.Resume)
        {
            RecoverToBerth();
            return;
        }
        _pending = null;
        ApplyPlayerControl();
        NotifyPlayer("安全泊位的落脚处受阻，请移开障碍后重试");
    }

    private void RestoreEnvironment(VoyageEnvironmentState environment)
    {
        var preset = (WeatherPreset)environment.WeatherPreset;
        if (_station.Ocean.Preset != preset) _station.SetWeatherPreset(preset);
        IslandTime? story = environment.StoryTime is { } time
            ? new(time.MinuteOfDay / IslandClock.MinutesPerHour, time.LunarPhase) : null;
        _station.Clock.RestoreVoyageClock(environment.MinuteOfDay / IslandClock.MinutesPerHour, environment.PlaybackSeconds, story);
        Sea.RestoreVoyageWaveTime(environment.WaveSeconds);
    }

    private void RestoreBoat(VoyageBoatState state)
    {
        _tiedBerth = state.TiedBerthId;
        if (state.Mooring == VoyageSaveMooring.Tied && TryBerth(_tiedBerth, out var berth))
        {
            _boat.Tie(_frame.LocalPosition(berth.Boat), berth.Yaw);
            return;
        }
        var anchor = new Vector2((float)(state.AnchorX - _frame.Origin.X), (float)(state.AnchorZ - _frame.Origin.Y));
        Vector3 position = Local(state.Position);
        Vector2 safe = _boundary.Constrain(Xz(state.Position), BoundaryFallbackInset);
        position.X = safe.X - _frame.Origin.X;
        position.Z = safe.Y - _frame.Origin.Y;
        _boat.Place(position, state.Yaw, new(state.Velocity.X, state.Velocity.Z),
            FromSaveMooring(state.Mooring), anchor, state.AnchorLength);
    }

    private void RestorePlayer(VoyagePlayerState state, Vector3 feet)
    {
        if (state.Driving) _player.TakeHelm(_boat.Seat, state.Yaw, state.Pitch);
        else _player.PlaceVoyager(feet, state.Yaw, state.Pitch, new(state.Velocity.X, state.Velocity.Y, state.Velocity.Z));
        if (_pending != null && TryBerth(_pending.Snapshot.LastSafeBerthId, out var berth)) _lastBerth = berth;
    }

    private VoyageSavePosition SavePosition(Vector3 local)
    {
        var position = _frame.ChartPosition(local);
        return new(position.X, position.Y, position.Z);
    }

    private Vector3 Local(VoyageSavePosition position) => _frame.LocalPosition(new VoyagePosition(position.X, position.Y, position.Z));
    private static VoyageSavePosition AtChart(Vector3 position) => new(position.X, position.Y, position.Z);
    private static Vector2 Xz(VoyageSavePosition position) => new((float)position.X, (float)position.Z);

    private static VoyageSaveMooring ToSaveMooring(BoatMooring mooring) => mooring switch
    {
        BoatMooring.Free => VoyageSaveMooring.Free,
        BoatMooring.Anchored => VoyageSaveMooring.Anchored,
        BoatMooring.Tied => VoyageSaveMooring.Tied,
        _ => throw new ArgumentOutOfRangeException(nameof(mooring)),
    };

    private static BoatMooring FromSaveMooring(VoyageSaveMooring mooring) => mooring switch
    {
        VoyageSaveMooring.Free => BoatMooring.Free,
        VoyageSaveMooring.Anchored => BoatMooring.Anchored,
        VoyageSaveMooring.Tied => BoatMooring.Tied,
        _ => throw new ArgumentOutOfRangeException(nameof(mooring)),
    };
}
