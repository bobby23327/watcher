using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Keeper;

public partial class VoyageResumeContinuationTest : WatchStartupTest
{
    private const ulong CanisterId = 901;
    private const double PlaybackSeconds = 620d;
    private const double LastMajorEndedAt = 575d;
    private const double CloudClock = 850d;
    private const float AuroraClock = 580f;
    private static readonly VoyageClimateShowerLease Shower = new(2, 19, 615d, 60d, 5000d, -4000d, 30f);

    protected override async Task RunTest()
    {
        try
        {
            await CheckOffshoreContinuation();
            await CheckCoastBlocksHull();
        }
        finally { await ClosePatrol(); }
        GD.Print("F5 and Return to Berth preserved the hoisted canister and voyage continuation, and an installed coast collider blocked an unsafe hull landing.");
        Quit();
    }

    private async Task CheckOffshoreContinuation()
    {
        var chart = VoyageChart.Load();
        WriteOffshoreContinuation(chart);
        await OpenFromStartup(waitForHome: false);
        await AwaitPlacement();
        Require(Player.Piloting && Game.Voyage.Origin != Vector2.Zero, "The fixture must resume offshore at a rebased helm.");
        RequireContinuation(chart.HomeBerth.Id);
        Game.Voyage.RequestBerthFromMenu();
        await AwaitPlacement();
        Require(!Player.Piloting, "Return to Berth must seat the voyage at WATCH with the keeper on foot.");
        RequireContinuation(chart.HomeBerth.Id);
    }

    private void WriteOffshoreContinuation(VoyageChart chart)
    {
        var position = new VoyageSavePosition(0, 0f, -1450d);
        var player = new VoyagePlayerState(position, 0f, 0f, default, Driving: true, Health: KeeperVitals.FullHealth);
        var equipment = VoyageBoatEquipmentState.Default with { TunedBeaconId = chart.HomeBerth.Id, BilgeLiters = 18f, BilgeAutoPumpActive = true };
        var hull = new VoyageBoatState(position, 0f, default, VoyageSaveMooring.Free, 0d, 0d, 0f, null, Equipment: equipment);
        var weather = new OffshoreWeatherResume("res://world/weather/processes/sea_breeze.tres", 0, 15d, 27, OffshoreWeatherMode.Automatic);
        var environment = new VoyageEnvironmentState(240d, (int)WeatherPreset.SeaBreeze, PlaybackSeconds, WeatherResume: weather,
            CloudClockSeconds: CloudClock, AuroraClockSeconds: AuroraClock, LastMajorStormEndedAt: LastMajorEndedAt,
            ClimateShowers: new(2, 0d, [Shower]));
        var offshore = new OffshoreVoyageState(47149, 0, 0d, false, 0d, 0d, [], [], 100, 0, 0f,
            OffshoreCanisterProgress.Unfound, PendingCanisterId: CanisterId);
        new VoyageStorage(SavePath, chart).Save(new(player, hull, chart.HomeBerth.Id, environment, Offshore: offshore));
    }

    private void RequireContinuation(string beaconId)
    {
        var snapshot = Game.Voyage.CreateSnapshotForTest();
        var mount = Game.Voyage.Boat.GetNode<MeshInstance3D>("HoistedCanister");
        Require(snapshot.Offshore?.PendingCanisterId == CanisterId && mount.Visible && mount.Mesh != null &&
            mount.Position.IsEqualApprox(new(-0.82f, 0.64f, 1.47f)), "The pending canister must be visible at its deck mount.");
        Require(snapshot.Boat.Equipment.TunedBeaconId == beaconId && snapshot.Boat.Equipment.BilgeAutoPumpActive == true,
            "The bearing target and bilge latch must survive placement.");
        var weather = snapshot.Environment;
        Require(weather.CloudClockSeconds >= CloudClock && weather.AuroraClockSeconds >= AuroraClock &&
            weather.LastMajorStormEndedAt == LastMajorEndedAt && weather.ClimateShowers.Leases.Contains(Shower),
            "Weather phases, storm cooldown and the active shower anchor must survive placement and rebasing.");
    }

    private async Task CheckCoastBlocksHull()
    {
        await ClosePatrol();
        var chart = VoyageChart.Load();
        var home = chart.HomeBerth;
        var start = VoyageOpeningPlan.AnchorAtLaunchStart(home);
        var offshore = (home.Boat - home.Land).Slide(Vector3.Up).Normalized() * 14f;
        var blocked = start.Position with { X = start.Position.X + offshore.X, Z = start.Position.Z + offshore.Z, Y = 2f };
        var hull = start with { Position = blocked, AnchorX = blocked.X, AnchorZ = blocked.Z };
        var environment = new VoyageEnvironmentState(360d, (int)WeatherPreset.SeaBreeze);
        new VoyageStorage(SavePath, chart).Save(new(WatchCoastMigration.OnDock(home), hull, home.Id, environment));
        void AttachObstruction(Node node)
        {
            if (node is Main game) game.Ready += () => AddCoastCollider(game, blocked);
        }
        NodeAdded += AttachObstruction;
        try { await OpenFromStartup(); }
        finally { NodeAdded -= AttachObstruction; }
        await AwaitPlacement();
        var recovered = Game.Voyage.CreateSnapshotForTest().Boat.Position;
        Require(!Game.Voyage.RestoredSavedLanding && Math.Abs(recovered.X - start.Position.X) < 1d &&
            Math.Abs(recovered.Z - start.Position.Z) < 1d, "An obstructed hull must fall back to the safe berth while the dock stays clear.");
    }

    private static void AddCoastCollider(Main game, VoyageSavePosition position)
    {
        var body = new StaticBody3D { Name = "ResumeFixtureFender" };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One } });
        game.Station.Coast.Harbour.AddChild(body);
        body.GlobalPosition = new((float)position.X, position.Y, (float)position.Z);
    }

    private async Task AwaitPlacement()
    {
        using var timer = CreateTimer(20d);
        while (Game.Voyage.IsPlacing && timer.TimeLeft > 0d) await ToSignal(this, SignalName.PhysicsFrame);
        Require(!Game.Voyage.IsPlacing, "The voyage must settle its landing before controls resume.");
    }
}
