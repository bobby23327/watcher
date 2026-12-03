using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Watcher.Domain.Keeper;

public partial class VoyageStorageRecoveryTest
{
    private void CheckKeeperCheckpointStorage()
    {
        CheckLegacyFormalWeather();
        RestoreFiles();
        var legacy = _storage.Load();
        Require(legacy.Snapshot.Player.Health == null && legacy.KeeperCheckpoint == null,
            "A legacy file unexpectedly invented health or a punched checkpoint.");
        var opening = new VoyageKeeperCheckpoint(WithHealth(_backup, KeeperVitals.FullHealth));
        var resume = WithHealth(_primary, 38f);
        _storage.SaveResume(resume, opening);
        RequireCheckpoint(_storage.Load(), resume, opening);
        var punch = CheckCheckpointPunch(resume, opening);
        CheckStaleCheckpointWrites(resume, opening);
        CheckCheckpointSurvivesResume(resume with { Supplies = punch.Snapshot.Supplies }, punch);
        CheckLargeKeeperCheckpoint();
        RestoreFiles();
    }

    private VoyageKeeperCheckpoint CheckCheckpointPunch(VoyageSnapshot resume, VoyageKeeperCheckpoint opening)
    {
        string before = File.ReadAllText(_path);
        var inventory = new SupplyInventory(resume.Supplies, null);
        var weather = new OffshoreWeatherResume("res://world/weather/processes/sea_breeze.tres", 0, 32d, 28571, OffshoreWeatherMode.Automatic);
        var standingAtClock = resume with
        {
            Player = resume.Player with { Health = 73f },
            Environment = resume.Environment with { WeatherResume = weather },
        };
        void Punch(VoyageSupplyState supplies) => _storage.SavePunch(standingAtClock with { Supplies = supplies }, opening);
        using (new FileStream(_path, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
            RequireThrows<IOException>(() => inventory.TrySaveWithCard(Punch), "A locked archive reported a successful checkpoint.");
        Require(inventory.SaveCards == VoyageSupplyState.StarterCards && File.ReadAllText(_path) == before,
            "A failed checkpoint advanced the save or spent a card.");

        Require(inventory.TrySaveWithCard(Punch), "The first punch did not commit an available card.");
        var loaded = _storage.Load();
        var expected = standingAtClock with { Supplies = inventory.Capture() };
        RequireCheckpoint(loaded, expected, new(expected, 1));
        Require(ReferenceEquals(loaded.Snapshot, loaded.KeeperCheckpoint.Snapshot) && loaded.Snapshot.Supplies.Count(VoyageSupplyState.SaveCardId) == 1,
            "One atomic punch must publish both slots with the spent card.");
        return loaded.KeeperCheckpoint;
    }

    private void CheckStaleCheckpointWrites(VoyageSnapshot resume, VoyageKeeperCheckpoint known)
    {
        var staleSession = new VoyageStorage(_path, _chart);
        var cards = new SupplyInventory(resume.Supplies, null);
        string primary = File.ReadAllText(_path);
        string backup = File.ReadAllText(BackupPath);
        RequireThrows<IOException>(() => staleSession.SaveResume(resume, known), "A stale session replaced the resume save.");
        void Punch(VoyageSupplyState supplies) => staleSession.SavePunch(resume with { Supplies = supplies }, known);
        RequireThrows<IOException>(() => cards.TrySaveWithCard(Punch), "A stale session advanced the punched checkpoint.");
        Require(cards.SaveCards == VoyageSupplyState.StarterCards &&
            File.ReadAllText(_path) == primary && File.ReadAllText(BackupPath) == backup,
            "A refused stale save changed a save file or debited a card.");
    }

    private void CheckCheckpointSurvivesResume(VoyageSnapshot resume, VoyageKeeperCheckpoint punch)
    {
        _storage.SaveResume(resume, punch);
        RequireCheckpoint(_storage.Load(), resume, punch);
        var wire = JsonNode.Parse(File.ReadAllText(_path)).AsObject();
        Require((int)wire["schemaVersion"] == VoyageStorage.KeeperVitalsSchemaVersion &&
            (int)wire["vitalsBaseSchemaVersion"] == VoyageStorage.SupplySchemaVersion,
            "Keeper health and rollback need a guarded schema and the previous resume schema.");
        wire["keeperCheckpoint"]["player"]["health"] = 0;
        File.WriteAllText(_path, wire.ToJsonString());
        var backup = _storage.Load();
        Require(backup.Status == VoyageLoadStatus.RecoveredBackup,
            "A checkpoint with no live keeper should fall back to the valid punched backup.");
        RequireCheckpoint(backup, punch.Snapshot, punch);
        wire["keeperCheckpoint"]["player"]["health"] = punch.Snapshot.Player.Health.Value;
        wire["keeperCheckpoint"]["environment"]["weatherResume"]["programPath"] = "res://missing-keeper-weather.tres";
        File.WriteAllText(_path, wire.ToJsonString());
        Require(_storage.Load().Status == VoyageLoadStatus.RecoveredBackup,
            "An unavailable checkpoint weather program did not select the valid backup.");
        wire.Remove("keeperCheckpoint");
        File.WriteAllText(_path, wire.ToJsonString());
        Require(_storage.Load().Status == VoyageLoadStatus.RecoveredBackup,
            "A free save missing its checkpoint body silently used the resume position.");
    }

    private void CheckLegacyFormalWeather()
    {
        var offshore = OffshoreFixture();
        _storage.Save(offshore);
        var legacy = _storage.Load();
        Require(legacy.HasSnapshot && legacy.Snapshot.Environment.WeatherResume == null &&
            legacy.Snapshot.FormalWeatherResume == offshore.Offshore.WeatherResume,
            "A pre-vitals voyage lost its formal weather program stored under offshore state.");
    }

    private void CheckLargeKeeperCheckpoint()
    {
        RestoreFiles();
        var resume = WithHealth(OffshoreFixture(), 51f);
        var boxes = Enumerable.Range(0, 64).ToImmutableSortedDictionary(index => $"fixture_supply_crate_{index}",
            _ => new SupplyBoxState(1, SupplyDropStatus.Unresolved));
        resume = resume with { Supplies = resume.Supplies with { Boxes = boxes } };
        var opening = new VoyageKeeperCheckpoint(resume with { Player = resume.Player with { Health = 82f } });
        _storage.SaveResume(resume, opening);
        Require(new FileInfo(_path).Length > 256 * 1024, "The combined fixture did not exceed the old snapshot size limit.");
        var loaded = _storage.Load();
        RequireCheckpoint(loaded, resume, opening);
        Require(loaded.Snapshot.Offshore.CollectedIds.SequenceEqual(resume.Offshore.CollectedIds) &&
            loaded.KeeperCheckpoint.Snapshot.Offshore.CollectedIds.SequenceEqual(opening.Snapshot.Offshore.CollectedIds),
            "The keeper revision lost an expanded offshore history.");
    }

    private static VoyageSnapshot WithHealth(VoyageSnapshot snapshot, float health) => snapshot with
    {
        Player = snapshot.Player with { Health = health },
        Supplies = VoyageSupplyState.Start(17),
    };

    private static void RequireCheckpoint(VoyageLoadResult loaded, VoyageSnapshot resume, VoyageKeeperCheckpoint checkpoint)
    {
        Require(loaded.HasSnapshot && MatchesSavedSlot(loaded.Snapshot, resume) && loaded.KeeperCheckpoint is { } saved &&
            saved.PunchSequence == checkpoint.PunchSequence && MatchesSavedSlot(saved.Snapshot, checkpoint.Snapshot),
            $"The resume and keeper rollback slots did not restore independently. {loaded.Detail}");
    }

    private static bool MatchesSavedSlot(VoyageSnapshot actual, VoyageSnapshot expected) =>
        actual.Player == expected.Player && actual.Boat == expected.Boat && actual.Environment == expected.Environment &&
        actual.Supplies.Items.SequenceEqual(expected.Supplies.Items) && actual.Supplies.Boxes.SequenceEqual(expected.Supplies.Boxes);
}
