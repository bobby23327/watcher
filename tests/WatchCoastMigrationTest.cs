using Godot;
using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class WatchCoastMigrationTest : AsyncSceneTest
{
    private static readonly VoyageBerth Home = new("watch_station", new(-42, 1.54f, 51.65f), new(-42, 0, 55.2f), -1.8286f);
    private static readonly VoyageSavePosition Offshore = new(-1125, 2f, 896);
    private static readonly VoyagePlayerState Walker = new(new(0, 22, 5), 1, 0, default, false);
    private static readonly VoyageBoatState Boat = new(new(-3, 0, 39), 0, new(1, 0, 2), VoyageSaveMooring.Free, 0, 0, 0, null);
    private static readonly VoyageSnapshot Original = new(Walker, Boat, "legacy_watch", new(720, 1, 42, 8, new(660, 0.4)));

    protected override Task RunTest()
    {
        string path = ProjectSettings.GlobalizePath($"user://migration-{Guid.NewGuid():N}.json");
        try
        {
            CheckStorageRevisions(path);
            CheckIndependentPlacement();
            CheckEquipmentPreserved();
            GD.Print("WATCH migration passed for both file revisions, alternate berth, offshore helm, anchor, backup and equipment.");
            Quit();
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".bak");
        }
        return Task.CompletedTask;
    }

    private static void CheckStorageRevisions(string path)
    {
        var chart = VoyageChart.Load();
        var home = chart.HomeBerth;
        var storage = new VoyageStorage(path, chart);
        storage.Save(Original);
        Check(storage.Load().Snapshot == Original, "A current save moved.");
        var envelope = JsonNode.Parse(File.ReadAllText(path)).AsObject();
        envelope["version"] = (int)VoyageCoastRevision.OriginalWatch;
        envelope["snapshot"]["lastSafeBerthId"] = "former_watch";
        File.WriteAllText(path, envelope.ToJsonString());
        var migrated = storage.Load();
        var moved = migrated.Snapshot;
        Check(migrated.CoastRevision == VoyageCoastRevision.OriginalWatch &&
            moved == new VoyageSnapshot(WatchCoastMigration.OnDock(home), WatchCoastMigration.TiedBoat(home),
                home.Id, Original.Environment), "Original WATCH did not move before berth validation.");
        storage.Save(moved);
        Check(storage.Load().Snapshot == moved, "Migration changed on its second load.");
        envelope["version"] = 999;
        File.WriteAllText(path, envelope.ToJsonString());
        var backup = storage.Load();
        Check(backup.Status == VoyageLoadStatus.RecoveredBackup &&
            backup.CoastRevision == VoyageCoastRevision.OriginalWatch && backup.Snapshot == moved,
            "Backup recovery lost the original coast revision.");
    }

    private static void CheckIndependentPlacement()
    {
        var remoteBoat = Boat with { Position = Offshore, Mooring = VoyageSaveMooring.Tied, TiedBerthId = "legacy_watch" };
        var localWalker = Upgrade(Original with { Boat = remoteBoat });
        Check(localWalker.Player == WatchCoastMigration.OnDock(Home) && localWalker.Boat == remoteBoat, "Distant boat moved.");
        var farWalker = Original with { Player = Walker with { Position = Offshore } };
        var localBoat = Upgrade(farWalker);
        Check(localBoat.Player == farWalker.Player && localBoat.LastSafeBerthId == farWalker.LastSafeBerthId &&
            localBoat.Boat == WatchCoastMigration.TiedBoat(Home), "Distant walker lost their berth.");
        var driving = Original with { Player = Walker with { Position = Boat.Position, Driving = true } };
        var moved = Upgrade(driving);
        Check(moved.Player.Driving && moved.Player.Position == moved.Boat.Position, "Relocated helm was detached.");
        var farHelm = driving with { Player = driving.Player with { Position = Offshore }, Boat = Boat with { Position = Offshore } };
        Check(Upgrade(farHelm) == farHelm, "A distant voyage moved.");
        var anchor = farHelm.Boat with { Mooring = VoyageSaveMooring.Anchored, Position = new(-130, 0, 10),
            AnchorX = -115, AnchorZ = 10, AnchorLength = 20 };
        Check(Upgrade(Original with { Boat = anchor }).Boat == WatchCoastMigration.TiedBoat(Home), "Stranded anchor survived.");
    }

    private static VoyageSnapshot Upgrade(VoyageSnapshot snapshot) =>
        WatchCoastMigration.Restore(snapshot, VoyageCoastRevision.OriginalWatch, Home);

    private static void CheckEquipmentPreserved()
    {
        var equipment = VoyageBoatEquipmentState.Default with { EngineRunning = false, BilgeLiters = 42f };
        var moving = Boat with { Equipment = equipment, Motion = new(0.12f, 0f, default) };
        var migrated = Upgrade(Original with { Boat = moving });
        Check(migrated.Boat.Equipment == equipment && (migrated.Boat with { Equipment = null }) == WatchCoastMigration.TiedBoat(Home),
            "Relocation did not preserve equipment independently of the tied hull state.");
    }

    private static void Check(bool condition, string failure)
    {
        if (!condition) throw new InvalidDataException(failure);
    }
}
