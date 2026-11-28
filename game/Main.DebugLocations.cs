using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class Main
{
    private const float IslandArrivalHeight = 24f;
    private Task<IReadOnlyList<IndexedDebugLocation>> _sceneLocationScan;
    private bool _sceneLocationsReady;

    private void RegisterChartDebugLocations()
    {
        if (DebugLocations == null) return;
        DebugLocations.RegisterIndexed(_voyage.Chart.Coasts.Select(island =>
            new DebugLocation($"island:{island.Id}", island.IslandName, () => IslandArrivalView(island))));
    }

    private Transform3D IslandArrivalView(VoyageCoastDefinition island)
    {
        var landing = island.Landing;
        var facing = new Vector3(island.Center.X - landing.X, 0f, island.Center.Y - landing.Z);
        var aim = facing.IsZeroApprox() ? Basis.FromEuler(new(0f, island.Heading, 0f)) : Basis.LookingAt(facing);
        return new(aim, _voyage.LocalPosition(landing) + Vector3.Up * IslandArrivalHeight);
    }

    private bool UpdateSceneDebugLocations()
    {
        if (_sceneLocationsReady) return true;
        if (_sceneLocationScan == null)
        {
            var sources = DebugLocationSources().ToArray();
            _sceneLocationScan = Task.Run(() => new DebugSceneLocationIndex().Read(sources));
        }
        if (!_sceneLocationScan.IsCompleted) return false;
        var locations = _sceneLocationScan.GetAwaiter().GetResult();
        DebugLocations.RegisterIndexed(locations.Select(location =>
            new DebugLocation(location.Id, location.Title, () => SceneLocationView(location))));
        _sceneLocationsReady = true;
        _sceneLocationScan = null;
        return true;
    }

    private IEnumerable<DebugLocationSource> DebugLocationSources()
    {
        if (!string.IsNullOrEmpty(Station.SceneFilePath))
            yield return StationLocationSource();
        if (_voyage == null) yield break;
        foreach (var coast in _voyage.Chart.Coasts)
        {
            var center = new Vector3(coast.Center.X, 0f, coast.Center.Y);
            yield return new(coast.CollisionAndTerrain, DebugSceneFrame.Chart, center);
            if (coast.Facilities.Length != 0) yield return new(coast.Facilities, DebugSceneFrame.Chart, center);
        }
    }

    private DebugLocationSource StationLocationSource()
    {
        var mounts = new Dictionary<string, Transform3D>();
        if (Station.Coast.Island is WindowStationIsland)
            mounts.Add(WindowStationRegions.SummitPath, WindowTowerSite.StationPose(Station));
        return new(Station.SceneFilePath, DebugSceneFrame.Station, Vector3.Zero, mounts);
    }

    private Transform3D SceneLocationView(IndexedDebugLocation location) =>
        location.Frame == DebugSceneFrame.Station
            ? (Station.GlobalTransform * location.View).Orthonormalized()
            : new(location.View.Basis.Orthonormalized(), _voyage.LocalPosition(location.View.Origin));
}
