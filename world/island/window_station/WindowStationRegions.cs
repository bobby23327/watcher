using Godot;
using System;
using System.IO;

internal sealed class WindowStationRegions
{
    internal const string SummitPath = "LighthouseSite";
    internal const string QuartersPath = SummitPath + "/Quarters";
    internal const string InstrumentsPath = "Instruments";
    internal const string HabitatPath = "BasaltIsland/CoastalHabitat";
    internal const string LighthouseAssetsPath = "res://game/opening_lighthouse_assets.tscn";
    private const string LayoutPath = "res://prototypes/twin_review/layouts/window.json";
    private const float PrefetchMeters = 85f;
    private const float IslandPrefetchRadius = 160f;
    private const float InstallationMeters = 42f;
    private const float ApproachMeters = 25f;
    private const double FirstAreaSeconds = 2;
    private const double DistantPrefetchSeconds = 8;
    private const double BetweenAreasSeconds = 1;

    private sealed class Area(string nodePath, string assetKey, Vector3[] centers, float approach, Area parent = null,
        string packPath = null, bool distantPrefetch = false)
    {
        internal readonly string NodePath = nodePath;
        internal readonly string AssetKey = assetKey;
        internal readonly bool DistantPrefetch = distantPrefetch;
        internal readonly Area Parent = parent;
        internal InstancePlaceholder Mount { get; private set; }
        internal string Path { get; private set; }
        internal VoyageSceneSlot Reader { get; private set; }
        internal bool Requested;
        internal bool Installed;
        internal ulong InstalledFrame;
        internal bool Blocks(Vector3 point) => approach > 0 && Distance(point) < approach * approach;
        internal float Distance(Vector3 point)
        {
            float nearest = float.PositiveInfinity;
            foreach (var center in centers) nearest = Mathf.Min(nearest, center.DistanceSquaredTo(point));
            return nearest;
        }
        internal bool Ready => Installed && Engine.GetPhysicsFrames() > InstalledFrame;

        internal void Resolve(InstancePlaceholder mount)
        {
            Mount = mount;
            Path = Mount.GetInstancePath();
            Reader = new(packPath ?? Path, Vector2.Zero, VoyageSceneSlot.Layer.Near);
        }

        internal void Request()
        {
            Requested = true;
            Parent?.Request();
        }
    }

    private readonly Area[] _areas;
    private readonly Area[] _lighthouseAreas;
    private readonly Area _summit;
    private readonly WatchStation _station;
    private readonly Transform3D _towerPose;
    private readonly int _openingFrame = Engine.GetFramesDrawn();
    private bool _drawn = DisplayServer.GetName() == "headless";
    private bool _openingHeld;
    private Area _reading;
    private ResourcePreloader _lighthouseAssets;
    private Node3D _landmark;
    private double _played;
    private double _nextInstall = FirstAreaSeconds;
    internal bool HasPresentedQuay => _played >= FirstAreaSeconds;

    internal WindowStationRegions(WatchStation station, WindowStationIsland island)
    {
        _station = station;
        _towerPose = island.Transform * island.TowerPose;
        _summit = new(SummitPath, "Tower", [_towerPose.Origin], ApproachMeters, packPath: LighthouseAssetsPath);
        _lighthouseAreas =
        [
            _summit,
            new(QuartersPath, "Quarters", [_towerPose.Origin], ApproachMeters, _summit),
            new(InstrumentsPath, "Instruments", [new(-96.8f, 22f, -12f), new(44f, 36f, -53.2f)], ApproachMeters),
        ];
        _areas =
        [
            .. _lighthouseAreas,
            new(HabitatPath, "CoastalHabitat", [new(-55f, 18f, 3f)], 0f, distantPrefetch: true),
        ];
    }

    internal static bool IsInOpeningLighthouse(Vector3 point)
    {
        using var layout = TerrainLayout.OpenDocument(LayoutPath);
        var tower = TerrainLayout.ReadVector(layout.RootElement.GetProperty("tower"));
        return tower.DistanceSquaredTo(point) < ApproachMeters * ApproachMeters;
    }

    internal void HoldOpening() => _openingHeld = true;
    internal void ReleaseOpening() => _openingHeld = false;

    internal void InstallLandmark(PackedScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (_summit.Installed) return;
        if (_landmark != null) throw new InvalidOperationException("The lighthouse landmark is already in the station.");
        _landmark = scene.Instantiate<Node3D>();
        _landmark.Name = "LighthouseLandmark";
        _landmark.Transform = _towerPose;
        _station.AddChild(_landmark);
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

    internal void LoadLighthouse(PackedScene scene)
    {
        BeginLighthouseInstall(scene);
        while (InstallNextLighthouseArea()) { }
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
        if (_drawn && !_openingHeld) _played += delta;
        if (InstallNextLighthouseArea()) return true;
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
            if (_openingHeld || !_drawn || _played < after) continue;
            float distance = area.Distance(near);
            if (!area.DistantPrefetch && distance >= PrefetchMeters * PrefetchMeters) continue;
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
        var scene = area.Reader.Release();
        if (area == _summit)
        {
            BeginLighthouseInstall(scene);
            InstallNextLighthouseArea();
        }
        else Install(area, scene);
        _nextInstall = _played + BetweenAreasSeconds;
    }

    private void BeginLighthouseInstall(PackedScene scene)
    {
        if (_lighthouseAssets != null) throw new InvalidOperationException("The lighthouse is already being installed.");
        if (scene == null || scene.ResourcePath != LighthouseAssetsPath)
            throw new InvalidDataException($"Expected the prepared lighthouse assets at {LighthouseAssetsPath}.");
        _lighthouseAssets = scene.Instantiate<ResourcePreloader>();
        _station.AddChild(_lighthouseAssets);
    }

    private bool InstallNextLighthouseArea()
    {
        if (_lighthouseAssets == null) return false;
        foreach (var area in _lighthouseAreas)
        {
            if (area.Installed) continue;
            if (area.Reader?.State == VoyageSceneSlot.Phase.Prepared) area.Reader.Release();
            Install(area, VoyageOpeningPlan.Require<PackedScene>(_lighthouseAssets, area.AssetKey), preparedLighthouseDetails: true);
            return true;
        }
        _lighthouseAssets.QueueFree();
        _lighthouseAssets = null;
        return false;
    }

    private void Install(Area area, PackedScene packed, bool preparedLighthouseDetails = false)
    {
        var instance = packed == null || packed.ResourcePath != area.Path ? null :
            _station.CreateRegion(area.Mount, packed, preparedLighthouseDetails);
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
        if (area == _summit) ReplaceLandmark();
        foreach (var dependent in _areas)
            if (dependent.Parent == area) Resolve(dependent);
    }

    private void ReplaceLandmark()
    {
        if (!GodotObject.IsInstanceValid(_landmark)) return;
        _landmark.Hide();
        _landmark.QueueFree();
        _landmark = null;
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
