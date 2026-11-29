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
    private static readonly TimeSpan ObstacleReadyTimeout = TimeSpan.FromMinutes(2);
    private ObstacleApproach _obstacleSite;
    private float _obstacleStart;

    private readonly record struct ObstacleApproach(string Name, Vector2 Center, Vector2 Outboard)
    {
        internal Vector2 PointAt(float distance) => Center + Outboard * distance;
        internal float Heading => Mathf.Atan2(Outboard.X, Outboard.Y);
    }

    private static ObstacleApproach ObstacleSite => HasOption("obstacle-fortress")
        ? new("fortress", new(-1014f, 321f), Vector2.Left)
        : new("platform", new(535f, 832f), Vector2.Right);

    private void OpenObstaclePatrol()
    {
        var weather = HasOption("squall") ? WeatherPreset.Squall : WeatherPreset.SeaBreeze;
        _game.StreamStationRegions = true;
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = _game.VoyageSavePath + ".cfg";
        var station = _game.GetNode<WatchStation>("WatchStation");
        if (station.SetWeatherPreset(weather) != Error.Ok)
            throw new InvalidOperationException($"Cannot initialize obstacle replay weather {weather}.");

        var chart = VoyageChart.Load();
        _obstacleSite = ResolveObstacleSite(chart);
        _obstacleStart = HasOption("obstacle-passage") ? PassageStartMeters : ObstacleStartMeters;
        var start = _obstacleSite.PointAt(_obstacleStart);
        var position = new VoyageSavePosition(start.X, 0f, start.Y);
        var player = new VoyagePlayerState(position, _obstacleSite.Heading, ObstacleHelmPitch, default, Driving: true);
        var boat = new VoyageBoatState(position, _obstacleSite.Heading, default, VoyageSaveMooring.Free, 0, 0, 0, null);
        var environment = new VoyageEnvironmentState(BudgetReplayHour * IslandClock.MinutesPerHour, (int)weather);
        new VoyageStorage(_game.VoyageSavePath, chart).Save(new(player, boat, chart.HomeBerth.Id, environment));

        // Main restores the isolated snapshot synchronously when it enters the tree.
        try { Root.AddChild(_game); }
        finally { File.Delete(ProjectSettings.GlobalizePath(_game.VoyageSavePath)); }
    }

    private static ObstacleApproach ResolveObstacleSite(VoyageChart chart)
    {
        if (!HasOption("obstacle-passage")) return ObstacleSite;
        string id = HasOption("obstacle-fortress") ? "fortress-01" : "platform-01";
        var obstacle = chart.Obstacles.Single(item => item.Id == id);
        return new(ObstacleSite.Name, obstacle.Center, obstacle.DirectionToChart(Vector2.Up));
    }

    private async Task RunObstacleReplay()
    {
        var site = _obstacleSite;
        var start = site.PointAt(_obstacleStart);
        await WaitForObstacleHelm(start);
        float rain = await WaitForObstacleRain();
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
        var stream = Runtime.GetNode<VoyageObstacleStreaming>("OffshoreObstacles");
        var counts = stream.ResidentCounts;
        Report($"Obstacle streaming: near={counts.Near}, proxies={counts.Proxy}, collision={counts.Collisions}, " +
            $"peak CPU={stream.PeakUpdateMillis:F2} ms.");
    }
}
