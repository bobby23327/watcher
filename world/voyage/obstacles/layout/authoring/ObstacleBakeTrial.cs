#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed record ObstacleBakeResult(int Seed, ObstacleBakeSite[] Sites,
    KeyValuePair<ObstacleRejection, int>[] Rejections, string Failure)
{
    internal bool Passed => Failure == null;
}

internal sealed class ObstacleBakeTrial(ObstacleBakeNavigation navigation)
{
    internal const float MacroCellMeters = 2048f;
    internal const float ReefCellMeters = 512f;
    internal const int RockVariants = 3;
    internal const int StructureVariants = 2;
    private const int LandmarkAttempts = 32;
    private const float RidgeHalfWidth = 0.14f;
    private const float RidgeGradientStep = ReefCellMeters / 8f;
    private const float CenterJitter = 0.35f;
    private const float MinimumLandmarkOffset = 365f;
    private const float MaximumLandmarkOffset = 570f;
    private const float YawStep = 0.001f;
    internal const string PlatformRoute = "watch-kittiwake";
    internal const string FortressRoute = "watch-legacy";

    internal static ReadOnlySpan<VoyageObstacleKind> Structures => [VoyageObstacleKind.Platform,
        VoyageObstacleKind.Fortress, VoyageObstacleKind.Bridge, VoyageObstacleKind.Dam, VoyageObstacleKind.Wreck];
    internal static ReadOnlySpan<VoyageObstacleKind> Reefs => [VoyageObstacleKind.BasaltArch,
        VoyageObstacleKind.BreathingReef, VoyageObstacleKind.Magnetite, VoyageObstacleKind.Blowhole];

    private readonly ObstacleBakeGrid _macro = new(navigation.Chart.Bounds, MacroCellMeters);
    private readonly ObstacleBakeGrid _meso = new(navigation.Chart.Bounds, ReefCellMeters);
    private readonly List<ObstacleBakeSite> _sites = [];
    private readonly HashSet<Vector2I> _macroCells = [];
    private readonly SortedDictionary<ObstacleRejection, int> _rejections = new();
    private ObstacleBakeRandom _random;

    internal ObstacleBakeResult Build(int seed)
    {
        _random = new((uint)seed);
        var failure = BuildMacro() ?? BuildMeso();
        // The fixed micro seed keys local furnishings and visual variation independently of streaming order.
        var sites = _sites.Select(site => new ObstacleBakeSite(site.Obstacle with
            { Seed = ObstacleBakeRandom.FeatureSeed(seed, site.Obstacle) })).ToArray();
        return new(seed, sites, _rejections.ToArray(), failure);
    }

    private string BuildMacro()
    {
        foreach (var kind in Structures)
        for (int variant = 0; variant < StructureVariants; variant++)
        {
            string routeId = LandmarkRoute(kind, variant);
            bool placed = routeId == null ? PlaceOffshore(kind, variant) : PlaceLandmark(kind, routeId);
            if (!placed) return $"No admissible macro site for {Identifier(kind, variant)}.";
        }
        return null;
    }

    private string BuildMeso()
    {
        _random = new(_random.Next());
        using var noise = new FastNoiseLite
        {
            Seed = (int)(_random.Next() & int.MaxValue),
            Frequency = 1f / ReefCellMeters,
            NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth,
            FractalType = FastNoiseLite.FractalTypeEnum.None,
        };
        using var samples = RidgeSamples(noise).GetEnumerator();
        for (int variant = 0; variant < RockVariants; variant++)
        foreach (var kind in Reefs)
            if (!PlaceReef(kind, variant, noise, samples)) return $"No admissible ridge site for {Identifier(kind, variant)}.";
        return null;
    }

    private bool PlaceLandmark(VoyageObstacleKind kind, string routeId)
    {
        var route = navigation.Routes.Single(candidate => candidate.Id == routeId);
        float side = kind == VoyageObstacleKind.Platform ? -1f : 1f;
        for (int i = 0; i < LandmarkAttempts; i++)
        {
            var station = route.Station(route.Length * _random.Between(0.40f, 0.74f));
            var center = station.Position + station.Right * (side * _random.Between(MinimumLandmarkOffset, MaximumLandmarkOffset));
            var site = Site(kind, 0, center, RandomYaw());
            var rejection = CheckMacro(site, route);
            if (Accept(site, rejection)) return true;
        }
        return false;
    }

    private bool PlaceOffshore(VoyageObstacleKind kind, int variant)
    {
        foreach (Rect2 cell in _macro.Cells().OrderBy(_ => _random.Next()))
        {
            var site = Site(kind, variant, Sample(cell), RandomYaw());
            if (Accept(site, CheckMacro(site, null))) return true;
        }
        return false;
    }

    private bool PlaceReef(VoyageObstacleKind kind, int variant, FastNoiseLite noise, IEnumerator<Vector2> samples)
    {
        while (samples.MoveNext())
        {
            var point = samples.Current;
            var site = Site(kind, variant, point, RidgeYaw(noise, point));
            if (Accept(site, navigation.Check(site, _sites))) return true;
        }
        return false;
    }

    private IEnumerable<Vector2> RidgeSamples(FastNoiseLite noise)
    {
        foreach (Rect2 cell in _meso.Cells().OrderBy(_ => _random.Next()))
        {
            Vector2 point = Sample(cell).Round();
            if (Mathf.Abs(noise.GetNoise2Dv(point)) <= RidgeHalfWidth) yield return point;
            else Reject(ObstacleRejection.OffRidge);
        }
    }

    private ObstacleRejection CheckMacro(ObstacleBakeSite site, BuoyRoute landmarkRoute)
    {
        if (_macroCells.Contains(_macro.Cell(site.Obstacle.Center))) return ObstacleRejection.MacroCellOccupied;
        var rejection = navigation.Check(site, _sites);
        if (rejection != ObstacleRejection.None) return rejection;
        if (landmarkRoute != null)
            return navigation.Observe(site, landmarkRoute) == null ? ObstacleRejection.LandmarkSightline : ObstacleRejection.None;
        return navigation.Routes.Any(route => ObstacleBakeNavigation.DistanceToTrack(site, route) <= ObstacleBakeNavigation.OffshoreSeparation)
            ? ObstacleRejection.OffshoreSeparation : ObstacleRejection.None;
    }

    private bool Accept(ObstacleBakeSite site, ObstacleRejection rejection)
    {
        if (rejection != ObstacleRejection.None)
        {
            Reject(rejection);
            return false;
        }
        if (site.Obstacle.IsMegastructure) _macroCells.Add(_macro.Cell(site.Obstacle.Center));
        _sites.Add(site);
        return true;
    }

    private void Reject(ObstacleRejection rejection) =>
        _rejections[rejection] = _rejections.GetValueOrDefault(rejection) + 1;

    private Vector2 Sample(Rect2 cell) => cell.GetCenter() + cell.Size
        * new Vector2(_random.Between(-CenterJitter, CenterJitter), _random.Between(-CenterJitter, CenterJitter));

    private float RandomYaw() => _random.Between(-Mathf.Pi, Mathf.Pi);

    private static float RidgeYaw(FastNoiseLite noise, Vector2 point)
    {
        var x = Vector2.Right * RidgeGradientStep;
        var z = Vector2.Down * RidgeGradientStep;
        float dx = noise.GetNoise2Dv(point + x) - noise.GetNoise2Dv(point - x);
        float dz = noise.GetNoise2Dv(point + z) - noise.GetNoise2Dv(point - z);
        return -new Vector2(-dz, dx).Angle();
    }

    private static ObstacleBakeSite Site(VoyageObstacleKind kind, int variant, Vector2 center, float yaw) =>
        new(new(Identifier(kind, variant), kind, variant, center.Round(), Mathf.Clamp(Mathf.Snapped(yaw, YawStep), -Mathf.Pi, Mathf.Pi), 0));

    internal static string LandmarkRoute(VoyageObstacleKind kind, int variant) => (kind, variant) switch
    {
        (VoyageObstacleKind.Platform, 0) => PlatformRoute,
        (VoyageObstacleKind.Fortress, 0) => FortressRoute,
        _ => null,
    };

    private static string Identifier(VoyageObstacleKind kind, int variant)
    {
        string stem = kind switch
        {
            VoyageObstacleKind.BasaltArch => "basalt-arch",
            VoyageObstacleKind.BreathingReef => "breathing-reef",
            _ => kind.ToString().ToLowerInvariant(),
        };
        return stem + "-" + (variant + 1).ToString("00", CultureInfo.InvariantCulture);
    }
}
#endif
