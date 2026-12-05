using Godot;
using System;
using System.Linq;

public partial class VoyageOpeningPlan : Node
{
    private const float LaunchLadderClearance = 1.55f;
    private static readonly Vector2 EvacuationStartChart = new(-420f, 680f);
    private const float EvacuationOpeningSpeed = 4.5f;
    private const float EvacuationOpeningPitch = 0.04f;
    internal sealed record Departure(string SavePath, VoyageChart Chart, VoyageStorage Storage,
        VoyageLoadResult Saved, Main.OpeningRoute Route, bool EvacuationCampaign = false,
        VoyageSnapshot OpeningSnapshot = null);

    private Departure _departure;

    public bool PrepareChart(VoyageChartDefinition definition)
    {
        if (_departure != null) throw new InvalidOperationException("The voyage opening is already prepared.");
        _departure = Read(VoyageStorage.DefaultPath, VoyageChart.Load(definition), streamRegions: true, evacuationCampaign: true);
        return true;
    }

    public Godot.Collections.Dictionary<StringName, string> GetLandingAssetsPaths()
    {
        var departure = _departure ?? throw new InvalidOperationException("Prepare the voyage before requesting landing assets.");
        var paths = new Godot.Collections.Dictionary<StringName, string>();
        if (VoyageSurfacePreparation.Supported)
            paths.Add(VoyageSurfacePreparation.ResourceKey, VoyageSurfacePreparation.ScenePath);
        if (departure.Route != Main.OpeningRoute.Offshore)
            paths.Add("HomeBerth", departure.Chart.Coasts.Single(coast => coast.Id == departure.Chart.HomeBerth.Id).CollisionAndTerrain);
        if (RequiresOpeningLighthouse(departure.Route))
            paths.Add("Lighthouse", WindowStationRegions.LighthouseAssetsPath);
        return paths;
    }

    // Saved views can see the original lantern at grazing angles before the player approaches the tower.
    internal static bool RequiresOpeningLighthouse(Main.OpeningRoute route) =>
        route is Main.OpeningRoute.CoastalResume or Main.OpeningRoute.Lighthouse or Main.OpeningRoute.Offshore;

    internal Departure Resolve(string savePath, bool evacuationCampaign = true)
    {
        var prepared = _departure ?? throw new InvalidOperationException("Prepare the voyage before attaching it to the patrol.");
        return string.Equals(savePath, prepared.SavePath, StringComparison.Ordinal) &&
            prepared.EvacuationCampaign == evacuationCampaign
            ? prepared : Read(savePath, prepared.Chart, streamRegions: true, evacuationCampaign);
    }

    internal static Departure Read(string savePath, VoyageChart chart, bool streamRegions, bool evacuationCampaign = true)
    {
        NarrativeCatalogLoader.Load();
        var storage = new VoyageStorage(VoyageRuntime.SavePathForLayout(savePath, chart.BuoyLayout, chart.ObstacleRevision),
            chart, VoyageStorage.BoatFormat.AnchorOnly);
        var saved = storage.Load();
        if (saved.HasSnapshot)
        {
            var route = streamRegions ? Classify(chart, saved.Snapshot) : Main.OpeningRoute.Harbour;
            return new(savePath, chart, storage, saved, route, evacuationCampaign);
        }
        if (evacuationCampaign)
            return new(savePath, chart, storage, saved, Main.OpeningRoute.Offshore, true, CreateEvacuationOpening(chart));
        return new(savePath, chart, storage, saved, Main.OpeningRoute.Harbour, false);
    }

    internal static VoyageSnapshot CreateEvacuationOpening(VoyageChart chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        Vector2 toWatch = -EvacuationStartChart;
        float yaw = Mathf.Atan2(-toWatch.X, -toWatch.Y);
        Vector2 forward = BoatDrive.Forward(yaw);
        var position = new VoyageSavePosition(EvacuationStartChart.X, 0f, EvacuationStartChart.Y);
        var velocity = new VoyageSaveVelocity(forward.X * EvacuationOpeningSpeed, 0f, forward.Y * EvacuationOpeningSpeed);
        var player = new VoyagePlayerState(position, yaw, EvacuationOpeningPitch, default, Driving: true);
        var boat = new VoyageBoatState(position, yaw, velocity, VoyageSaveMooring.Free, 0d, 0d, 0f, null,
            Motion: new(0f, 0f, default), Equipment: VoyageBoatEquipmentState.Default);
        var environment = new VoyageEnvironmentState(EvacuationDirector.OpeningHour * IslandClock.MinutesPerHour,
            (int)WeatherPreset.SeaBreeze);
        return new(player, boat, chart.HomeBerth.Id, environment);
    }

    private static Main.OpeningRoute Classify(VoyageChart chart, VoyageSnapshot snapshot)
    {
        var hull = ChartHullLanding(chart, snapshot.Boat);
        var player = ChartPoint(snapshot.Player.Position);
        var focus = LandingFocus(snapshot.Player, hull, player);
        if (snapshot.Player.Driving &&
            IsOpenWater(chart, Xz(player)) && IsOpenWater(chart, Xz(focus)))
            return Main.OpeningRoute.Offshore;
        return WindowStationRegions.IsInOpeningLighthouse(focus) ? Main.OpeningRoute.Lighthouse : Main.OpeningRoute.CoastalResume;
    }

    private static bool IsOpenWater(VoyageChart chart, Vector2 point) =>
        !chart.Coasts.Any(coast => VoyageChartIndex.Distance(coast, point) <= VoyageStreaming.SafeApproachDistance) &&
        !chart.Obstacles.Any(obstacle => obstacle.DistanceTo(point) <= VoyageObstacleStreaming.SafetyDistance);

    internal static Transform3D ChartHullLanding(VoyageChart chart, VoyageBoatState state)
    {
        var safe = VoyageBoundary.Constrain(chart.Bounds, Xz(ChartPoint(state.Position)), VoyageBoundary.FallbackClearance);
        var basis = state.Motion is { } motion
            ? Basis.FromEuler(new(motion.Pitch, state.Yaw, motion.Roll))
            : new Basis(Vector3.Up, state.Yaw);
        return new(basis, new Vector3(safe.X, state.Position.Y, safe.Y));
    }

    internal static Vector3 LaunchWaterPosition(VoyageBerth start)
    {
        var offshore = (start.Boat - start.Land).Slide(Vector3.Up).Normalized();
        return start.Boat + offshore * LaunchLadderClearance;
    }

    internal static VoyageBoatState AnchorAtLaunchStart(VoyageBerth start)
    {
        var afloat = LaunchWaterPosition(start);
        return new(new(afloat.X, afloat.Y, afloat.Z), start.Yaw, default, VoyageSaveMooring.Anchored,
            afloat.X, afloat.Z, SurveyBoat.ShelteredAnchorSwing, null);
    }

    internal static Vector3 LandingFocus(VoyagePlayerState player, Transform3D hull, Vector3 feet)
    {
        if (player.DeckFeet is { } deck) return hull * deck.LocalPosition;
        return player.Driving ? hull.Origin : feet;
    }

    internal static T Require<T>(ResourcePreloader assets, StringName name) where T : Resource =>
        assets.GetResource(name) as T ?? throw new InvalidOperationException($"The opening assets require {name} ({typeof(T).Name}).");

    private static Vector3 ChartPoint(VoyageSavePosition point) => new((float)point.X, point.Y, (float)point.Z);
    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);
}
