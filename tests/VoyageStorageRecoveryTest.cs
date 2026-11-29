using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using FileAccess = System.IO.FileAccess;

public partial class VoyageStorageRecoveryTest : AsyncSceneTest
{
    private const int CurrentVersion = (int)VoyageCoastRevision.WindowWatch;
    private const int FutureVersion = CurrentVersion + 1;
    private const int FutureSchema = VoyageStorage.OffshoreSchemaVersion + 1;
    private const int UnsupportedVersion = 0;
    private const int OversizedTextLength = 65 * 1024;
    private const string Truncated = "{{\"version\":{0},\"snapshot\":{{";
    private VoyageChart _chart;
    private VoyageStorage _storage;
    private VoyageSnapshot _primary;
    private VoyageSnapshot _backup;
    private string _path;
    private string _primaryJson;
    private string _backupJson;
    private string BackupPath => _path + ".bak";

    protected override Task RunTest()
    {
        _path = ProjectSettings.GlobalizePath($"user://voyage-storage-{Guid.NewGuid():N}.json");
        try
        {
            CreateFixtures();
            CheckCloudWallStorage();
            CheckHillStorage();
            CheckHullMotionStorage();
            CheckHillSwellStorage();
            CheckOffshoreStorage();
            CheckMissingAndCorruptFiles();
            CheckChartFailures();
            CheckLockedFiles();
            CheckVersions();
            CheckOversizedKnownVersions();
            CheckOversizedUnknownVersion();
            CheckInterruptedWrite();
            CheckConcurrentSaves();
            GD.Print("Voyage storage passed candidate selection, version guards, interrupted writes, and concurrent rotation.");
            Quit();
        }
        finally
        {
            File.Delete(_path);
            File.Delete(BackupPath);
        }
        return Task.CompletedTask;
    }

    private void CreateFixtures()
    {
        _chart = VoyageChart.Load();
        var berth = _chart.HomeBerth;
        _backup = new(WatchCoastMigration.OnDock(berth), WatchCoastMigration.TiedBoat(berth),
            berth.Id, new(8 * IslandClock.MinutesPerHour, (int)WeatherPreset.DeadCalm));
        _primary = _backup with { Environment = _backup.Environment with { MinuteOfDay = 10 * IslandClock.MinutesPerHour } };
        _storage = new(_path, _chart);
        _storage.Save(_backup);
        _storage.Save(_primary);
        _primaryJson = File.ReadAllText(_path);
        _backupJson = File.ReadAllText(BackupPath);
        var loaded = _storage.Load();
        Require(loaded.Status == VoyageLoadStatus.Loaded && loaded.Source == VoyageSaveSource.Primary && loaded.Snapshot == _primary,
            "An available primary did not take precedence over the backup.");
        Require(_backupJson != _primaryJson, "Saving a valid primary did not rotate its predecessor.");
    }

    private void CheckMissingAndCorruptFiles()
    {
        File.Delete(_path);
        RequireBackup("No snapshot exists");
        File.Delete(BackupPath);
        Require(_storage.Load().Status == VoyageLoadStatus.Missing, "Two missing files were not reported as missing.");

        RestoreFiles();
        File.WriteAllText(_path, string.Format(Truncated, CurrentVersion));
        RequireBackup($"version {CurrentVersion}");
        File.WriteAllText(BackupPath, "{");
        var failure = _storage.Load();
        Require(failure.Status == VoyageLoadStatus.Invalid && !failure.HasSnapshot &&
            failure.Detail.Contains("Primary voyage") && failure.Detail.Contains("Backup voyage"),
            "The two damaged candidates were not both reported.");

        RestoreFiles();
        var envelope = ParsePrimary();
        envelope["unmapped"] = true;
        File.WriteAllText(_path, envelope.ToJsonString());
        RequireBackup("unmapped");
    }

    private void CheckChartFailures()
    {
        CheckInvalidContent(state => state["lastSafeBerthId"] = "missing_safe_berth", "Unknown safe berth");
        CheckInvalidContent(state => state["boat"]["tiedBerthId"] = "missing_tied_berth", "Unknown tied berth");
        CheckInvalidContent(state => state["player"]["position"]["x"] = _chart.Bounds.End.X, "player position");
        CheckInvalidContent(state => state["boat"]["position"]["z"] = _chart.Bounds.Position.Y - 1f, "boat position");
        CheckInvalidContent(state => state["environment"]["weatherPreset"] = int.MaxValue, "Unknown weather preset");
        CheckInvalidContent(state =>
        {
            state["boat"]["mooring"] = nameof(VoyageSaveMooring.Anchored);
            state["boat"]["anchorLength"] = 25f;
            state["boat"]["anchorX"] = _chart.Bounds.End.X;
        }, "anchor position");
        CheckInvalidContent(state =>
        {
            state["player"]["driving"] = true;
            state["player"]["position"]["x"] = _chart.Bounds.GetCenter().X;
        }, "pilot is too far");
    }

    private void CheckInvalidContent(Action<JsonObject> alter, string reason)
    {
        RestoreFiles();
        var envelope = ParsePrimary();
        alter(envelope["snapshot"].AsObject());
        File.WriteAllText(_path, envelope.ToJsonString());
        RequireBackup(reason);
        File.Delete(BackupPath);
        var failure = _storage.Load();
        Require(failure.Status == VoyageLoadStatus.InvalidContent && failure.Version == CurrentVersion && failure.Detail.Contains(reason),
            $"Expected a chart rejection for {reason}.");
    }

    private void CheckLockedFiles()
    {
        RestoreFiles();
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            RequireBackup();
            RequireThrows<IOException>(() => _storage.Save(_backup), "An unreadable primary was overwritten.");
            File.Delete(BackupPath);
            Require(_storage.Load().Status == VoyageLoadStatus.Unavailable, "The unreadable primary was reported as damaged.");
        }
        Require(File.ReadAllText(_path) == _primaryJson, "A failed write changed the unreadable primary.");
        RestoreFiles();
        using (new FileStream(BackupPath, FileMode.Open, FileAccess.Read, FileShare.None))
            RequireThrows<IOException>(() => _storage.Save(_backup), "The writer tried to rotate over an unreadable backup.");
        RequireOriginalFiles();
    }

    private void CheckVersions()
    {
        RestoreFiles();
        var envelope = ParsePrimary();
        envelope["version"] = UnsupportedVersion;
        File.WriteAllText(_path, envelope.ToJsonString());
        RequireBackup("Unsupported snapshot version");
        File.Delete(BackupPath);
        Require(_storage.Load().Status == VoyageLoadStatus.UnsupportedVersion, "The unsupported version was reported as corrupt.");
        File.WriteAllText(BackupPath, _backupJson);
        _storage.Save(_primary);
        RequireOriginalFiles();

        envelope["version"] = FutureVersion;
        envelope["unmapped"] = true;
        var future = envelope.ToJsonString();
        File.WriteAllText(_path, future);
        RequireBackup("written by a newer version");
        RequireThrows<VoyageProtectedSaveException>(() => _storage.Save(_primary), "A future primary was overwritten.");
        Require(File.ReadAllText(_path) == future && File.ReadAllText(BackupPath) == _backupJson, "The newer primary or its backup changed.");
        CheckFutureBackup();
    }

    private void CheckFutureBackup()
    {
        RestoreFiles();
        var futureBackup = new JsonObject { ["schemaVersion"] = FutureSchema, ["payload"] = new string('x', OversizedTextLength) };
        var future = futureBackup.ToJsonString();
        File.WriteAllText(BackupPath, future);
        _storage.Save(_primary);
        Require(File.ReadAllText(BackupPath) == future, "Rotation overwrote a backup from a newer schema.");
        File.Delete(_path);
        var unavailable = _storage.Load();
        Require(unavailable.Status == VoyageLoadStatus.FutureVersion && unavailable.Source == VoyageSaveSource.Backup &&
            unavailable.Version == FutureSchema, "A newer schema was reported as corrupt.");
    }

    private void CheckOversizedKnownVersions()
    {
        foreach (int version in new[] { (int)VoyageCoastRevision.OriginalWatch, CurrentVersion })
        {
            RestoreFiles();
            var envelope = ParsePrimary();
            envelope["version"] = version;
            envelope["payload"] = new string('x', OversizedTextLength);
            File.WriteAllText(_path, envelope.ToJsonString());
            RequireBackup("exceeds its storage limit");
            _storage.Save(_primary);
            RequireOriginalFiles();
        }
    }

    private void CheckOversizedUnknownVersion()
    {
        RestoreFiles();
        var large = new JsonObject { ["payload"] = new string('x', OversizedTextLength), ["schemaVersion"] = FutureSchema };
        var future = large.ToJsonString();
        File.WriteAllText(_path, future);
        RequireBackup("exceeds the read limit and its version is unknown");
        RequireThrows<VoyageProtectedSaveException>(() => _storage.Save(_primary), "A future primary with a late version was overwritten.");
        Require(File.ReadAllText(_path) == future && File.ReadAllText(BackupPath) == _backupJson, "Saving changed the protected files.");
        File.Delete(BackupPath);
        var load = _storage.Load();
        Require(load.Status == VoyageLoadStatus.OversizedUnknownVersion && load.Source == VoyageSaveSource.Primary &&
            load.Version == null, "The loader did not distinguish a version beyond the read limit.");

        RestoreFiles();
        File.WriteAllText(BackupPath, future);
        _storage.Save(_primary);
        Require(File.ReadAllText(BackupPath) == future, "Rotation did not preserve the backup with a late version.");
    }

    private void CheckInterruptedWrite()
    {
        RestoreFiles();
        string abandoned = _path + ".interrupted.tmp";
        File.WriteAllText(abandoned, _backupJson);
        try
        {
            var boat = _primary.Boat with { Mooring = VoyageSaveMooring.Free, TiedBerthId = new string('x', OversizedTextLength) };
            RequireThrows<InvalidDataException>(() => _storage.Save(_backup with { Boat = boat }),
                "A write beyond the limit replaced an existing file.");
            RequireOriginalFiles();
            Require(_storage.Load().Snapshot == _primary, "An interrupted writer's temporary file was selected.");
            var pattern = Path.GetFileName(_path) + ".*.tmp";
            Require(Directory.GetFiles(Path.GetDirectoryName(_path), pattern).Length == 1,
                "A failed write left a temporary file beside the interrupted writer's file.");
        }
        finally { File.Delete(abandoned); }
    }

    private void CheckConcurrentSaves()
    {
        RestoreFiles();
        File.WriteAllText(_path, "{");
        var other = new VoyageStorage(_path, _chart);
        Parallel.Invoke(() => _storage.Save(_backup), () => other.Save(_primary));
        var latest = _storage.Load().Snapshot;
        var previous = new VoyageStorage(BackupPath, _chart).Load().Snapshot;
        Require((latest == _primary && previous == _backup) || (latest == _backup && previous == _primary),
            "Concurrent writers did not preserve both committed snapshots.");
    }

    private void RestoreFiles()
    {
        File.WriteAllText(_path, _primaryJson);
        File.WriteAllText(BackupPath, _backupJson);
    }

    private void CheckCloudWallStorage()
    {
        var wall = new VoyageCloudWallState(234f, -6000, 8f, -729, 2630.5);
        var active = _primary with { Environment = _primary.Environment with { CloudWall = wall } };
        _storage.Save(active);
        var envelope = JsonNode.Parse(File.ReadAllText(_path)).AsObject();
        Require((int)envelope["schemaVersion"] == VoyageStorage.CloudWallSchemaVersion, "A cloud-wall save needs a forward guard.");
        Require(_storage.Load().Snapshot == active, "The saved cloud wall lost its chart plane, age or wind.");
        envelope["snapshot"]["environment"]["cloudWall"]["speedMetersPerSecond"] = 0;
        File.WriteAllText(_path, envelope.ToJsonString());
        var recovered = _storage.Load();
        Require(recovered.Status == VoyageLoadStatus.RecoveredBackup && recovered.Snapshot == _primary &&
            recovered.Detail.Contains("cloud wall"), "Invalid wall data must fall back to the old wall-free snapshot.");
        RestoreFiles();
        var growing = active with { Environment = active.Environment with { CloudWall = wall with { AgeSeconds = 22.5, FormationSeconds = 90d } } };
        _storage.Save(growing);
        var formation = JsonNode.Parse(File.ReadAllText(_path)).AsObject();
        Require((int)formation["schemaVersion"] == VoyageStorage.CloudWallFormationSchemaVersion && _storage.Load().Snapshot == growing,
            "The formation clock must round-trip in a forward-protected snapshot.");
        formation["snapshot"]["environment"]["cloudWall"].AsObject().Remove("formationSeconds");
        File.WriteAllText(_path, formation.ToJsonString());
        Require(_storage.Load().Status == VoyageLoadStatus.RecoveredBackup, "A forming snapshot silently became a mature wall.");
        RestoreFiles();
    }

    private JsonObject ParsePrimary() => JsonNode.Parse(_primaryJson).AsObject();

    private void CheckOffshoreStorage()
    {
        var active = OffshoreFixture();
        _storage.Save(active);
        var json = File.ReadAllText(_path);
        var envelope = JsonNode.Parse(json).AsObject();
        var loaded = _storage.Load().Snapshot;
        Require(json.Length > OversizedTextLength && (int)envelope["schemaVersion"] == VoyageStorage.OffshoreSchemaVersion &&
            (int)envelope["environmentSchema"] == VoyageStorage.OceanHillFormationSchemaVersion,
            "A full offshore collection needed the expanded schema and a protected environment header.");
        var offshore = active.Offshore;
        var restored = loaded.Offshore;
        Require(loaded with { Offshore = null } == active with { Offshore = null } &&
            restored == offshore with { CollectedIds = restored.CollectedIds, RetiringItems = restored.RetiringItems } &&
            restored.CollectedIds.SequenceEqual(offshore.CollectedIds) && restored.RetiringItems.SequenceEqual(offshore.RetiringItems),
            "Offshore progression, the active weather stage, or buoy and ocean state did not round-trip.");
        CheckOffshoreRejection(json, data => data["snapshot"]["offshore"]["weatherResume"]["programPath"] = "res://missing-weather.tres");
        CheckOffshoreRejection(json, data => data["snapshot"]["offshore"]["retiringItems"][0]["chartX"] = _chart.Bounds.End.X);
        CheckOffshoreRejection(json, data => data["snapshot"]["offshore"].AsObject().Remove("stormLowSeconds"));
        CheckOffshoreRejection(json, data => data["snapshot"].AsObject().Remove("offshore"));
        CheckOffshoreRejection(json, data => data["schemaVersion"] = VoyageStorage.BuoyMooringSchemaVersion);
        RestoreFiles();
    }

    private VoyageSnapshot OffshoreFixture()
    {
        var layout = _chart.BuoyLayout;
        var buoy = layout.Placements.First(placement => placement.Kind == VoyageBuoyKind.MooringDrum);
        var boat = _primary.Boat with
        {
            Position = new(buoy.Anchor.X, 0f, buoy.Anchor.Y),
            Mooring = VoyageSaveMooring.TiedToBuoy,
            AnchorX = 0d, AnchorZ = 0d,
            TiedBerthId = null,
            Motion = new(0.2f, -0.1f, new(0.03f, 0.08f, 0.01f)),
            BuoyMooring = new(layout.Revision, buoy.Id, SurveyBoat.MinimumBuoyRopeLength),
        };
        var environment = _primary.Environment with
        {
            PlaybackSeconds = 620,
            WaveSeconds = 29,
            CloudWall = new(180, 70, 6, 27, 8, 90),
            OceanHills = new(null, [], new(0.65f, 1.88f, 7.5)),
        };
        var ids = Enumerable.Range(1, OffshoreVoyageState.MaximumCollectedIds)
            .Select(index => ulong.MaxValue - (ulong)(OffshoreVoyageState.MaximumCollectedIds - index)).ToArray();
        var weather = new OffshoreWeatherResume("res://world/weather/processes/storm_landfall.tres", 2, 91.5, -253, OffshoreWeatherMode.Directed);
        var offshore = new OffshoreVoyageState(47149, 3, 205, true, 20, 7.5, ids,
            [new(125, 3, buoy.Anchor.X + 4, buoy.Anchor.Y, 1.8f, -0.03f, 510)],
            72, 1, 0.7f, OffshoreCanisterProgress.ChartRecovered, weather);
        return _primary with { Boat = boat, Environment = environment, Offshore = offshore };
    }

    private void CheckOffshoreRejection(string json, Action<JsonObject> alter)
    {
        var envelope = JsonNode.Parse(json).AsObject();
        alter(envelope);
        File.WriteAllText(_path, envelope.ToJsonString());
        var recovered = _storage.Load();
        Require(recovered.Status == VoyageLoadStatus.RecoveredBackup && recovered.Snapshot == _primary,
            $"An invalid offshore snapshot did not restore the older voyage. {recovered.Detail}");
    }

    private void RequireOriginalFiles() =>
        Require(File.ReadAllText(_path) == _primaryJson && File.ReadAllText(BackupPath) == _backupJson, "The known save pair changed.");

    private void RequireBackup(string reason = "")
    {
        var loaded = _storage.Load();
        Require(loaded.Status == VoyageLoadStatus.RecoveredBackup && loaded.Source == VoyageSaveSource.Backup
            && loaded.Snapshot == _backup && (reason.Length == 0 || loaded.Detail.Contains(reason, StringComparison.OrdinalIgnoreCase)),
            $"Expected the previous snapshot after rejecting the primary for {reason}. {loaded.Detail}");
    }

    private static void RequireThrows<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
