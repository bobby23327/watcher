using Godot;
using System;
using System.IO;
using System.Threading.Tasks;
using Watcher.Domain.Environment;

public partial class ReleaseStartupFixtures : AsyncSceneTest
{
    private const string OutputVariable = "WATCHER_STARTUP_FIXTURE_OUTPUT";
    private const string IslandSurvey = "res://prototypes/twin_review/layouts/window.json";
    private const float OffshoreNorthing = -1450f;
    private const float OffshoreLookPitch = 0.08f;
    private const double OffshorePlaybackSeconds = 95d;
    private const int MorningMinutes = 570;

    protected override Task RunTest()
    {
        var output = System.Environment.GetEnvironmentVariable(OutputVariable);
        ArgumentException.ThrowIfNullOrWhiteSpace(output);
        string directory = Path.GetFullPath(output);
        var chart = VoyageChart.Load();
        var relative = VoyageRuntime.SavePathForLayout(VoyageStorage.DefaultPath, chart.BuoyLayout, chart.ObstacleRevision);
        string fileName = Path.GetFileName(relative);
        Write(directory, "summit", fileName, chart, Summit(chart.HomeBerth));
        Write(directory, "offshore", fileName, chart, Offshore(chart.HomeBerth));
        Quit();
        return Task.CompletedTask;
    }

    private static VoyageSnapshot Summit(VoyageBerth berth)
    {
        using var reader = new ReviewLayout();
        var layout = reader.Read(IslandSurvey);
        var summitRoute = layout["summit_route"].AsVector3Array();
        var tower = WindowTowerAccess.Pose(layout["tower"].AsVector3(), summitRoute[^1]);
        var feet = tower * WindowTowerAccess.PorchLanding;
        float yaw = tower.Basis.Orthonormalized().GetEuler().Y;
        var player = new VoyagePlayerState(new(feet.X, feet.Y, feet.Z), yaw, 0f, default, Driving: false);
        var boatPosition = berth.Boat;
        var boat = new VoyageBoatState(new(boatPosition.X, boatPosition.Y, boatPosition.Z), berth.Yaw,
            default, VoyageSaveMooring.Tied, boatPosition.X, boatPosition.Z, 0f, berth.Id);
        return new(player, boat, berth.Id, new(MorningMinutes, (int)WeatherPreset.SeaBreeze));
    }

    private static VoyageSnapshot Offshore(VoyageBerth berth)
    {
        var position = new VoyageSavePosition(0d, 0f, OffshoreNorthing);
        var player = new VoyagePlayerState(position, Mathf.Pi, OffshoreLookPitch, default, Driving: true);
        var boat = new VoyageBoatState(position, Mathf.Pi, default, VoyageSaveMooring.Free, 0d, 0d, 0f, null);
        return new(player, boat, berth.Id, new(0d, (int)WeatherPreset.SeaBreeze, OffshorePlaybackSeconds));
    }

    private static void Write(string directory, string landing, string fileName, VoyageChart chart, VoyageSnapshot snapshot)
    {
        var path = Path.Combine(directory, landing, fileName);
        if (File.Exists(path)) throw new IOException($"Choose a fresh fixture directory. {path} already exists.");
        var storage = new VoyageStorage(path, chart);
        storage.Save(snapshot);
        var saved = storage.Load();
        if (!saved.HasSnapshot || saved.Snapshot.Player != snapshot.Player)
            throw new InvalidDataException($"The {landing} fixture could not be restored at its saved position: {saved.Detail}.");
        GD.Print($"Startup fixture landing={landing} file={path}");
    }
}
