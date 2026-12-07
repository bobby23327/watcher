using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

public partial class VoyageStorageRecoveryTest
{
    private const string DirectedStormPath = "res://world/weather/processes/evacuation_superstorm.tres";
    private const string SeaBreezePath = "res://world/weather/processes/sea_breeze.tres";

    private void CheckWaveOneRecovery()
    {
        CheckFullyOccupiedCompassMigration();
        CheckIncompatibleAutomaticWeather();
        CheckIncompleteCloudWall();
        CheckUnsafeHullRecovery();
        CheckRestartDeletionOrder();
        CheckOptionalContinuation();
    }

    private void CheckFullyOccupiedCompassMigration()
    {
        RestoreFiles();
        var keeper = new KeeperVoyageState(true,
        [
            new(KeeperItemId.MarineRadio, KeeperItemLocation.Held, KeeperHand.Left),
            new(KeeperItemId.SpareValve, KeeperItemLocation.Held, KeeperHand.Right),
            new(KeeperItemId.Keys, KeeperItemLocation.Hook, Hook: ChestHook.Left),
            new(KeeperItemId.Telescope, KeeperItemLocation.Hook, Hook: ChestHook.MiddleLeft, Filter: TelescopeFilter.Clear),
            new(KeeperItemId.Lantern, KeeperItemLocation.Hook, Hook: ChestHook.MiddleRight, Lit: true),
            new(KeeperItemId.Marlinspike, KeeperItemLocation.Hook, Hook: ChestHook.Right),
            new(KeeperItemId.FuseBox, KeeperItemLocation.Parked, KeeperHand.Left, KeeperHand.Left, ParkedOrder: 0),
            new(KeeperItemId.Spanner, KeeperItemLocation.Parked, KeeperHand.Right, KeeperHand.Right, ParkedOrder: 0),
            new(KeeperItemId.BiscuitTin, KeeperItemLocation.Box),
        ]);
        _storage.Save(_primary with { Keeper = keeper });
        var migrated = _storage.Load().Snapshot.Keeper.WithStartingTreatments();
        migrated.Validate();
        Require(migrated.Items.Single(item => item.Id == KeeperItemId.Compass) ==
            new KeeperSavedItem(KeeperItemId.Compass, KeeperItemLocation.Held, KeeperHand.Right),
            "The compass must take the freed right hand in a full pre-compass inventory.");
        Require(migrated.Items.Single(item => item.Id == KeeperItemId.SpareValve) ==
            new KeeperSavedItem(KeeperItemId.SpareValve, KeeperItemLocation.Box) &&
            keeper.Items.Where(item => item.Id != KeeperItemId.SpareValve).All(migrated.Items.Contains),
            "The carried valve must return to its box and the other assignments must survive.");
    }

    private void CheckIncompatibleAutomaticWeather()
    {
        RestoreFiles();
        var storm = new OffshoreWeatherResume(DirectedStormPath, 0, 0d, 1, OffshoreWeatherMode.Directed);
        var breeze = new OffshoreWeatherResume(SeaBreezePath, 0, 0d, 1, OffshoreWeatherMode.Automatic);
        var resume = WithHealth(_primary, 50f) with { Environment = _primary.Environment with { WeatherResume = storm } };
        var checkpoint = new VoyageKeeperCheckpoint(WithHealth(_backup, 70f) with
        {
            Environment = _backup.Environment with { WeatherResume = breeze },
        }, 1);
        _storage.SaveResume(resume, checkpoint);
        _storage.SaveResume(resume with { Player = resume.Player with { Health = 51f } }, checkpoint);
        Require(_storage.Load().Status == VoyageLoadStatus.Loaded, "The authored automatic and directed processes must load.");
        string primary = File.ReadAllText(_path);
        var envelope = JsonNode.Parse(primary);
        envelope["snapshot"]["environment"]["weatherResume"]["mode"] = (int)OffshoreWeatherMode.Automatic;
        RequireWeatherBackup(envelope, resume, checkpoint);

        envelope = JsonNode.Parse(primary);
        envelope["keeperCheckpoint"]["environment"]["weatherResume"]["programPath"] = DirectedStormPath;
        RequireWeatherBackup(envelope, resume, checkpoint);
    }

    private void RequireWeatherBackup(JsonNode envelope, VoyageSnapshot resume, VoyageKeeperCheckpoint checkpoint)
    {
        File.WriteAllText(_path, envelope.ToJsonString());
        var recovered = _storage.Load();
        Require(recovered.Status == VoyageLoadStatus.RecoveredBackup && recovered.Detail.Contains("outside the catalog"),
            $"Incompatible automatic weather hid the recoverable backup. {recovered.Detail}");
        RequireCheckpoint(recovered, resume, checkpoint);
    }

    private void CheckIncompleteCloudWall()
    {
        RestoreFiles();
        var wall = new VoyageCloudWallState(234f, -6000d, 8f, 3, 120d);
        var intact = _backup with { Environment = _backup.Environment with { CloudWall = wall } };
        _storage.Save(intact);
        _storage.Save(intact with { Environment = intact.Environment with { MinuteOfDay = _primary.Environment.MinuteOfDay } });
        var envelope = JsonNode.Parse(File.ReadAllText(_path));
        var environment = envelope["snapshot"]["environment"].AsObject();
        environment.Remove("cloudWall");
        RequireIntactWallBackup(envelope, intact);
        environment["cloudWall"] = null;
        RequireIntactWallBackup(envelope, intact);
    }

    private void RequireIntactWallBackup(JsonNode envelope, VoyageSnapshot intact)
    {
        File.WriteAllText(_path, envelope.ToJsonString());
        var result = _storage.Load();
        Require(result.Status == VoyageLoadStatus.RecoveredBackup && result.Snapshot == intact && result.Detail.Contains("requires a cloud wall"),
            $"An incomplete schema 3 snapshot hid the intact cloud wall. {result.Detail}");
    }

    private void CheckUnsafeHullRecovery()
    {
        RestoreFiles();
        var boat = _primary.Boat with { Mooring = VoyageSaveMooring.Anchored, TiedBerthId = null,
            Position = new(-6500d, 0f, 0d), AnchorX = -6490d, AnchorZ = 0d, AnchorLength = 8f,
            Motion = new(0f, 0.35f, default) };
        var snapshot = _primary with { Boat = boat, Player = _primary.Player with { Position = boat.Position, Driving = true } };
        _storage.Save(snapshot);
        Require(_storage.Load().Snapshot == snapshot, "A heeled hull with legitimate anchor drift did not round-trip.");
        string payload = File.ReadAllText(_path);
        File.WriteAllText(BackupPath, _backupJson);
        var envelope = JsonNode.Parse(payload);
        envelope["snapshot"]["boat"]["anchorX"] = 6500d;
        File.WriteAllText(_path, envelope.ToJsonString());
        RequireBackup("too far from its anchor");

        envelope = JsonNode.Parse(payload);
        envelope["snapshot"]["boat"]["motion"]["roll"] = MathF.PI;
        File.WriteAllText(_path, envelope.ToJsonString());
        RequireBackup("capsized");
    }

    private void CheckRestartDeletionOrder()
    {
        RestoreFiles();
        if (OperatingSystem.IsWindows())
        {
            using (new FileStream(BackupPath, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read))
                RequireThrows<IOException>(() => _storage.DeleteFiles(), "Restart unexpectedly removed a locked backup.");
            RequireOriginalFiles();
        }
        _storage.DeleteFiles();
        Require(_storage.Load().Status == VoyageLoadStatus.Missing, "Restart left a loadable voyage behind.");
    }

    private void CheckOptionalContinuation()
    {
        RestoreFiles();
        var snapshot = WithHealth(OffshoreFixture(), 51f);
        var environment = snapshot.Environment with
        {
            CloudClockSeconds = 843.75d, AuroraClockSeconds = 628.5f, LastMajorStormEndedAt = 555d,
            ClimateShowers = new(2, 0d, [new(2, 19, 615d, 45d, 8400d, -950d, 30f)]),
        };
        snapshot = snapshot with
        {
            Player = snapshot.Player with { KeeperSecondsSinceDamage = 1.25f },
            Boat = snapshot.Boat with { Equipment = snapshot.Boat.Equipment with { BilgeAutoPumpActive = true, TunedBeaconId = _chart.HomeBerth.Id } },
            Environment = environment,
            Offshore = snapshot.Offshore with { PendingCanisterId = 124, WeatherResume = snapshot.Offshore.WeatherResume with
                { AutomaticWeatherDraws = 12, LastAutomaticProgramIndex = 2 } },
            EvacuationLanternClutchEngaged = false, EvacuationEmergencyBreakerClosed = true, EvacuationElapsedSeconds = 464.5d,
        };
        _storage.Save(snapshot);
        var saved = _storage.Load().Snapshot;
        Require(saved.Player == snapshot.Player && saved.Boat == snapshot.Boat &&
            saved.Offshore.PendingCanisterId == snapshot.Offshore.PendingCanisterId && saved.FormalWeatherResume == snapshot.FormalWeatherResume &&
            saved.EvacuationLanternClutchEngaged == false && saved.EvacuationEmergencyBreakerClosed == true && saved.EvacuationElapsedSeconds == 464.5d &&
            (saved.Environment with { ClimateShowers = environment.ClimateShowers }) == environment &&
            saved.Environment.ClimateShowers.LastWindowIndex == environment.ClimateShowers.LastWindowIndex &&
            saved.Environment.ClimateShowers.OffsetSeconds == environment.ClimateShowers.OffsetSeconds &&
            saved.Environment.ClimateShowers.Leases.SequenceEqual(environment.ClimateShowers.Leases),
            "The optional voyage continuation values changed on load.");
    }
}
