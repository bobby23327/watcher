using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const float ObstacleStartMeters = 1_000f;
    private const float ObstacleFarGateMeters = 780f;
    private const float ObstacleNearGateMeters = 430f;
    private const float ObstacleStandOffMeters = 180f;
    private const float PassageStartMeters = 120f;
    private const float ObstacleHelmPitch = -0.10f;
    private const float ObstacleRainTolerance = 0.1f;
    private const string ObstacleOutputVariable = "WATCHER_OBSTACLE_REPLAY_OUTPUT";
    private static readonly TimeSpan ObstacleReadyTimeout = TimeSpan.FromMinutes(2);
    private ObstacleApproach _obstacleSite;
    private ObstacleCourse _obstacleCourse;
    private Vector2 _obstacleStart;

    private readonly record struct ObstacleApproach(string Name, Vector2 Center, Vector2 Outboard)
    {
        internal Vector2 PointAt(float distance) => Center + Outboard * distance;
        internal float Heading => Mathf.Atan2(Outboard.X, Outboard.Y);
    }

    private void OpenObstaclePatrol()
    {
        var chart = VoyageChart.Load();
        float heading = PrepareObstacleCourse(chart);
        ConfigureObstacleOutput();
        var weather = HasOption("squall") ? WeatherPreset.Squall : WeatherPreset.SeaBreeze;
        _game.StreamStationRegions = true;
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = _game.VoyageSavePath + ".cfg";
        var station = _game.GetNode<WatchStation>("WatchStation");
        if (station.SetWeatherPreset(weather) != Error.Ok)
            throw new InvalidOperationException($"Cannot initialize obstacle replay weather {weather}.");

        var position = new VoyageSavePosition(_obstacleStart.X, 0f, _obstacleStart.Y);
        var player = new VoyagePlayerState(position, heading, ObstacleHelmPitch, default, Driving: true);
        var boat = new VoyageBoatState(position, heading, default, VoyageSaveMooring.Free, 0, 0, 0, null);
        var environment = new VoyageEnvironmentState(BudgetReplayHour * IslandClock.MinutesPerHour, (int)weather);
        new VoyageStorage(_game.VoyageSavePath, chart).Save(new(player, boat, chart.HomeBerth.Id, environment));

        // Main restores the isolated snapshot synchronously when it enters the tree.
        try { Root.AddChild(_game); }
        finally { File.Delete(ProjectSettings.GlobalizePath(_game.VoyageSavePath)); }
    }

    private float PrepareObstacleCourse(VoyageChart chart)
    {
        _obstacleCourse = ResolveObstacleCourse(chart);
        if (_obstacleCourse != null)
        {
            _obstacleStart = _obstacleCourse.Checkpoints[0].Point;
            return _obstacleCourse.Heading;
        }
        bool fortress = HasOption("obstacle-fortress");
        bool passage = HasOption("obstacle-passage");
        string id = fortress ? "fortress-01" : "platform-01";
        var obstacle = chart.Obstacles.Single(item => item.Id == id);
        var outboard = passage ? obstacle.DirectionToChart(Vector2.Up) : fortress ? Vector2.Left : Vector2.Right;
        _obstacleSite = new(fortress ? "fortress" : "platform", obstacle.Center, outboard);
        _obstacleStart = _obstacleSite.PointAt(passage ? PassageStartMeters : ObstacleStartMeters);
        return _obstacleSite.Heading;
    }

    private void ConfigureObstacleOutput()
    {
        string path = System.Environment.GetEnvironmentVariable(ObstacleOutputVariable);
        if (string.IsNullOrEmpty(path)) return;
        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException($"{ObstacleOutputVariable} must be an absolute filesystem directory.");
        string root = Path.GetFullPath(path);
        Directory.CreateDirectory(root);
        _wallOutputRoot = root;
        _game.VoyageSavePath = ReplayOutputPath($"voyage-replay-{Guid.NewGuid():N}.json");
    }

    private async Task RunObstacleReplay()
    {
        await WaitForObstacleHelm(_obstacleStart);
        float rain = await WaitForObstacleRain();
        if (_obstacleCourse != null)
        {
            await RunObstacleCourse(_obstacleCourse, rain);
            return;
        }
        var site = _obstacleSite;
        Report($"Obstacle approach {site.Name}: center={site.Center}, start={BoatPoint()}, rain={rain:F1} mm/h.");
        if (HasOption("obstacle-passage"))
        {
            await RunObstacleLeg(site, "entry", 30f);
            await RunObstacleLeg(site, "passage", -PassageStartMeters);
            return;
        }
        await RunObstacleLeg(site, "offshore", ObstacleFarGateMeters);
        await RunObstacleLeg(site, "handoff", ObstacleNearGateMeters);
        await RunObstacleLeg(site, "approach", ObstacleStandOffMeters);
    }

    private async Task WaitForObstacleHelm(Vector2 start)
    {
        var wait = Stopwatch.StartNew();
        while (Runtime.IsPlacing || !_game.Player.HasControlInput)
        {
            if (wait.Elapsed >= ObstacleReadyTimeout)
                throw new TimeoutException($"Could not resume the obstacle replay helm at {start}.");
            await NextFrame();
        }
        if (!_game.Player.Piloting || Boat.Mooring != BoatMooring.Free || BoatPoint().DistanceTo(start) > OpenSeaArrival)
            throw new InvalidOperationException($"Obstacle replay expected the free helm at {start}, got {BoatPoint()}.");
    }

    private async Task<float> WaitForObstacleRain()
    {
        var weather = _game.Station.Ocean;
        float target = (weather.Preset == WeatherPreset.Squall ? weather.StormWeather : weather.FairWeather).RainRate;
        var wait = Stopwatch.StartNew();
        while (true)
        {
            float rain = weather.RainRateAt(_game.Player.Lens.GlobalPosition);
            if (Mathf.Abs(rain - target) <= ObstacleRainTolerance) return rain;
            if (wait.Elapsed >= ObstacleReadyTimeout)
                throw new TimeoutException($"Obstacle replay rain at the helm is {rain:F1} mm/h, expected {target:F1} mm/h.");
            await NextFrame();
        }
    }

    private async Task RunObstacleLeg(ObstacleApproach site, string phase, float distance)
    {
        string label = $"obstacle_{site.Name}_{phase}";
        var target = site.PointAt(distance);
        long started = Stopwatch.GetTimestamp();
        await RunLeg(label, target, OpenSeaArrival);
        var elapsed = Stopwatch.GetElapsedTime(started).TotalSeconds;
        Report($"{label}: reached {target} within {OpenSeaArrival:F0} m in {elapsed:F2} wall seconds, " +
            $"range from {site.Name} center {BoatPoint().DistanceTo(site.Center):F1} m.");
        ReportObstacleStreaming(Runtime.GetNode<VoyageObstacleStreaming>("OffshoreObstacles"));
    }

    private static void ReportObstacleStreaming(VoyageObstacleStreaming stream)
    {
        var counts = stream.ResidentCounts;
        Report($"Obstacle streaming: near={counts.Near}, proxies={counts.Proxy}, collision={counts.Collisions}, " +
            $"peak CPU={stream.PeakUpdateMillis:F2} ms.");
    }
}
