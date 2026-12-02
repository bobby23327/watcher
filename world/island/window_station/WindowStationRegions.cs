using Godot;
using System;
using System.IO;
using System.Linq;

internal sealed class WindowStationRegions
{
    internal const string SummitPath = "LighthouseSite";
    internal const string QuartersPath = SummitPath + "/Quarters";
    internal const string InstrumentsPath = "Instruments";
    internal const string HabitatPath = "BasaltIsland/CoastalHabitat";
    private const float PrefetchMeters = 85f;
    private const float IslandPrefetchRadius = 160f;
    private const float InstallationMeters = 42f;
    private const float ApproachMeters = 25f;
    private const double FirstAreaSeconds = 2;
    private const double DistantPrefetchSeconds = 8;
    private const double BetweenAreasSeconds = 1;

    private sealed class Area(string nodePath, Vector3[] centers, float approach, Area parent = null, bool offshoreLandmark = false)
    {
        internal readonly string NodePath = nodePath;
        internal readonly Area Parent = parent;
        internal InstancePlaceholder Mount { get; private set; }
        internal string Path { get; private set; }
        internal VoyageSceneSlot Reader { get; private set; }
        internal bool Requested;
        internal bool Installed;
        internal ulong InstalledFrame;
        internal bool Blocks(Vector3 point) => approach > 0 &&
            centers.Any(center => center.DistanceSquaredTo(point) < approach * approach);

        internal float Distance(Vector3 point) => offshoreLandmark
            ? centers.Min(center => new Vector2(center.X - point.X, center.Z - point.Z).LengthSquared())
            : centers.Min(center => center.DistanceSquaredTo(point));
        internal bool Ready => Installed && Engine.GetPhysicsFrames() > InstalledFrame;

        internal void Resolve(InstancePlaceholder mount)
        {
            Mount = mount;
            Path = Mount.GetInstancePath();
            Reader = new(Path, Vector2.Zero, VoyageSceneSlot.Layer.Near);
        }

        internal void Request()
        {
            Requested = true;
            Parent?.Request();
        }
    }

    private readonly Area[] _areas;
    private readonly Area _summit;
    private readonly WatchStation _station;
    private readonly int _openingFrame = Engine.GetFramesDrawn();
    private bool _drawn = DisplayServer.GetName() == "headless";
    private Area _reading;
    private double _played;
    private double _nextInstall = FirstAreaSeconds;
    internal bool HasPresentedQuay => _played >= FirstAreaSeconds;

    internal WindowStationRegions(WatchStation station, WindowStationIsland island)
    {
        _station = station;
        var tower = island.Transform * island.TowerPose.Origin;
        _summit = new Area(SummitPath, [tower], ApproachMeters, offshoreLandmark: true);
        _areas =
        [
            _summit,
            new(QuartersPath, [tower], ApproachMeters, _summit),
            new(InstrumentsPath, [new(-96.8f, 22f, -12f), new(44f, 36f, -53.2f)], ApproachMeters),
            new(HabitatPath, [new(-55f, 18f, 3f)], 0f),
        ];
    }

    internal void ResolveRoots()
    {
        foreach (var area in _areas)
            if (area.Parent == null) Resolve(area);
    }

    private void Resolve(Area area)
    {
        var mount = _station.GetNode(area.NodePath);
        if (mount is Node3D resident) Register(area, resident);
        else if (mount is InstancePlaceholder placeholder) area.Resolve(placeholder);
        else throw new InvalidDataException($"Invalid island area mount at {area.NodePath}.");
    }

    internal void LoadAll()
    {
        foreach (var area in _areas)
            LoadImmediately(area);
    }

    internal void LoadLighthouse()
    {
        foreach (var area in _areas)
            // The tower circuit, acoustic fixtures and rigging share the instrument mast.
            if (area.NodePath is SummitPath or QuartersPath or InstrumentsPath) LoadImmediately(area);
    }

    private void LoadImmediately(Area area)
    {
        if (!area.Installed) Install(area, ResourceLoader.Load<PackedScene>(area.Path));
    }

    internal bool AllowApproach(Vector3 point)
    {
        var local = _station.ToLocal(point);
        bool ready = true;
        foreach (var area in _areas)
        {
            if (area.Ready || !area.Blocks(local)) continue;
            area.Request();
            ready = false;
        }
        return ready;
    }

    internal bool IsLighthouseApproach(Vector3 point) => _summit.Blocks(_station.ToLocal(point));

    internal bool RequestFacility(string path)
    {
        Area requested = null;
        foreach (var area in _areas)
        {
            if (area.Installed || (path != area.NodePath && !path.StartsWith(area.NodePath + "/", StringComparison.Ordinal))) continue;
            if (requested == null || area.NodePath.Length > requested.NodePath.Length) requested = area;
        }
        requested?.Request();
        return requested != null;
    }

    internal bool Tick(Vector3 eye, double delta)
    {
        _drawn |= Engine.GetFramesDrawn() > _openingFrame;
        if (_drawn) _played += delta;
        if (PollRead()) return true;
        var near = _station.ToLocal(eye);
        if (TryInstall(near)) return true;
        float range = PrefetchRange(near);
        var next = Select(near, VoyageSceneSlot.Phase.Unloaded, range, FirstAreaSeconds);
        if (next == null) return false;
        Read(next);
        return true;
    }

    internal void AdvanceSummitPreview()
    {
        if (_summit.Installed || PollRead()) return;
        if (_summit.Reader.State == VoyageSceneSlot.Phase.Prepared) InstallPrepared(_summit);
        else Read(_summit);
    }

    private bool PollRead()
    {
        if (_reading == null) return false;
        if (_reading.Reader.State == VoyageSceneSlot.Phase.Reading) _reading.Reader.Poll();
        RequireRead(_reading);
        if (_reading.Reader.State == VoyageSceneSlot.Phase.Prepared) _reading = null;
        return true;
    }

    private void Read(Area area)
    {
        _reading = area;
        area.Reader.Request();
        RequireRead(area);
    }

    private float PrefetchRange(Vector3 eye) => _played >= DistantPrefetchSeconds &&
        new Vector2(eye.X, eye.Z).LengthSquared() <= IslandPrefetchRadius * IslandPrefetchRadius
            ? float.PositiveInfinity : PrefetchMeters;

    private Area Select(Vector3 near, VoyageSceneSlot.Phase phase, float range, double after)
    {
        Area best = null;
        float nearest = range * range;
        foreach (var area in _areas)
        {
            if (area.Installed || area.Reader?.State != phase) continue;
            if (area.Requested) return area;
            if (!_drawn || _played < after) continue;
            float distance = area.Distance(near);
            if (distance >= nearest) continue;
            nearest = distance;
            best = area;
        }
        return best;
    }

    private bool TryInstall(Vector3 near)
    {
        var area = Select(near, VoyageSceneSlot.Phase.Prepared, InstallationMeters, _nextInstall);
        if (area == null) return false;
        InstallPrepared(area);
        return true;
    }

    private void InstallPrepared(Area area)
    {
        Install(area, area.Reader.Release());
        _nextInstall = _played + BetweenAreasSeconds;
    }

    private void Install(Area area, PackedScene packed)
    {
        var instance = packed == null ? null : area.Mount.CreateInstance(true, packed) as Node3D;
        if (instance == null)
            throw new InvalidDataException($"Cannot install island area {area.Path}.");
        Register(area, instance);
    }

    private void Register(Area area, Node3D instance)
    {
        if (!instance.IsNodeReady()) throw new InvalidDataException($"Island area {area.NodePath} is unready.");
        _station.BindRegion(instance);
        area.Installed = true;
        area.InstalledFrame = Engine.GetPhysicsFrames();
        foreach (var dependent in _areas)
            if (dependent.Parent == area) Resolve(dependent);
    }

    private void RequireRead(Area area)
    {
        if (area.Reader.State != VoyageSceneSlot.Phase.Failed) return;
        _reading = null;
        throw new InvalidDataException($"Cannot stream island area {area.Path}: {area.Reader.Failure}.");
    }

    internal void Pause(SceneTree tree)
    {
        _reading?.Reader.Drain(tree);
    }
}
