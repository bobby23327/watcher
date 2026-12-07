using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal sealed class WindowStationRegions
{
    internal const string SummitPath = "LighthouseSite";
    internal const string QuartersPath = SummitPath + "/Quarters";
    internal const string InstrumentsPath = "Instruments";
    internal const string HabitatPath = "BasaltIsland/CoastalHabitat";
    internal const string LighthouseAssetsPath = "res://game/opening_lighthouse_assets.tscn";
    private const string LayoutPath = "res://world/island/window_station/window_layout.json";
    private const float PrefetchMeters = 85f;
    private const float IslandPrefetchRadius = 160f;
    private const float InstallationMeters = 42f;
    private const float ApproachMeters = 25f;
    private const double FirstAreaSeconds = 2;
    private const double DistantPrefetchSeconds = 8;
    private const double BetweenAreasSeconds = 1;
    private enum InstallOrigin { Patrol, SummitPreview }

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
        internal bool HasMountOverrides { get; private set; }
        internal PackedScene Prepared;
        internal Node3D Staged;
        internal RegionalGraphicsWarmup Warmup;
        internal VoyageSceneAssembly Assembly;
        internal List<CollisionShape3D> StagedColliders;
        internal bool RevealAfterAssembly;
        internal Node3D Instance;
        internal ulong InstalledFrame;
        internal bool Installed => Instance != null;
        internal bool Blocks(Vector3 point) => approach > 0 && Distance(point) < approach * approach;
        internal float Distance(Vector3 point)
        {
            float nearest = float.PositiveInfinity;
            foreach (var center in centers) nearest = Mathf.Min(nearest, center.DistanceSquaredTo(point));
            return nearest;
        }
        internal bool Ready => Installed && Instance.IsInsideTree() && Engine.GetPhysicsFrames() > InstalledFrame;

        internal void Resolve(InstancePlaceholder mount)
        {
            Mount = mount;
            Path = Mount.GetInstancePath();
            using var overrides = mount.GetStoredValues();
            HasMountOverrides = overrides.Count != 0;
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
    private PackedScene _previewLighthousePack;
    private Node3D _landmark;
    private double _played;
    private double _nextInstall = FirstAreaSeconds;
    internal bool HasPresentedQuay => _played >= FirstAreaSeconds;
    internal Node3D Summit => _summit.Instance;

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
        foreach (var area in _lighthouseAreas)
        {
            if (area.Installed) continue;
            InstallImmediately(area, LighthouseAreaScene(area), loadOpeningDetails: area == _summit || area.Parent == _summit);
        }
        ReleaseLighthouseAssets();
    }

    private void LoadImmediately(Area area)
    {
        if (!area.Installed) InstallImmediately(area, ResourceLoader.Load<PackedScene>(area.Path));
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

    internal void Tick(Vector3 eye, double delta)
    {
        _drawn |= Engine.GetFramesDrawn() > _openingFrame;
        if (_drawn && !_openingHeld) _played += delta;
        PollRead();
        var near = _station.ToLocal(eye);
        var ready = RequestedArea() ?? NextCommittedArea() ??
            Select(near, VoyageSceneSlot.Phase.Prepared, InstallationMeters, _nextInstall);
        if ((ready?.Requested == true || !_station.AdvanceStormFixtures()) && ready != null) Advance(ready);
        if (_reading == null && Select(near, VoyageSceneSlot.Phase.Unloaded, PrefetchRange(near), FirstAreaSeconds) is { } next)
            Read(next);
    }

    internal void AdvanceSummitPreview()
    {
        if (_summit.Installed) return;
        PollRead();
        if (_summit.Prepared != null || _lighthouseAssets != null || _summit.Reader.State == VoyageSceneSlot.Phase.Prepared)
            Advance(_summit, InstallOrigin.SummitPreview);
        else if (_reading == null) Read(_summit);
    }

    internal void EndSummitPreview()
    {
        if (_previewLighthousePack is not { } pack) return;
        _previewLighthousePack = null;
        if (_summit.Requested) return;
        RetireStaged(_summit);
        _summit.Prepared = null;
        _summit.Reader.Reuse(pack);
        _lighthouseAssets.QueueFree();
        _lighthouseAssets = null;
    }

    private void PollRead()
    {
        if (_reading == null) return;
        if (_reading.Reader.State == VoyageSceneSlot.Phase.Reading) _reading.Reader.Poll();
        RequireRead(_reading);
        if (_reading.Reader.State != VoyageSceneSlot.Phase.Prepared) return;
        if (_reading.Installed || _reading.Prepared != null) _reading.Reader.Release();
        _reading = null;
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
            if (area.Installed || area.Prepared != null || area.Reader?.State != phase) continue;
            if (_lighthouseAssets != null && area.AssetKey != null) continue;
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

    private Area RequestedArea()
    {
        foreach (var area in _areas)
        {
            if (!area.Requested || area.Installed || area.Reader == null) continue;
            if (area.Prepared != null || area.Reader.State == VoyageSceneSlot.Phase.Prepared ||
                (_lighthouseAssets != null && area.AssetKey != null)) return area;
        }
        return null;
    }

    private Area NextCommittedArea()
    {
        foreach (var area in _areas)
            if (area.Prepared != null) return area;
        if (_lighthouseAssets != null)
            foreach (var area in _lighthouseAreas)
                if (!area.Installed) return area;
        return null;
    }

    private void Advance(Area area, InstallOrigin origin = InstallOrigin.Patrol)
    {
        if (area.Warmup is { IsComplete: false, CanAdvance: false }) return;
        if (!RegionalStreamFrameBudget.TryClaim(_station, RegionalStreamLane.StationRegion)) return;
        if (area.Staged == null) Stage(area, origin);
        else if (area.Assembly != null) AdvanceHabitat(area);
        else if (area.Warmup == null) area.Warmup = RegionalGraphicsWarmup.Create(_station, area.Staged);
        else if (!area.Warmup.IsComplete) area.Warmup.Advance();
        else if (area.NodePath == HabitatPath) BeginHabitatAssembly(area);
        else AttachStaged(area);
    }

    private void Stage(Area area, InstallOrigin origin)
    {
        if (area.Prepared == null) Prepare(area, origin);
        if (area.Prepared == null) return;
        if (area.HasMountOverrides)
        {
            // Godot resolves authored NodePath overrides against the incoming instance and its live parent.
            InstallImmediately(area, area.Prepared);
            return;
        }
        area.Staged = area.Prepared.Instantiate<Node3D>();
    }

    private static void BeginHabitatAssembly(Area area)
    {
        var instance = area.Staged;
        area.StagedColliders = [];
        foreach (CollisionShape3D shape in instance.FindChildren("*", "CollisionShape3D", true, false))
        {
            if (shape.Disabled) continue;
            area.StagedColliders.Add(shape);
            shape.Disabled = true;
        }
        var paths = new NodePath[instance.GetChildCount()];
        for (int i = 0; i < paths.Length; i++) paths[i] = instance.GetPathTo(instance.GetChild(i));
        area.Assembly = new(instance, paths, null);
        area.RevealAfterAssembly = instance.Visible;
        instance.Hide();
        instance.Name = "CoastalHabitatStaging";
        instance.SetMultiplayerAuthority(area.Mount.GetMultiplayerAuthority());
        area.Warmup.Dispose();
        area.Warmup = null;
        area.Mount.GetParent().AddChild(instance);
    }

    private void AdvanceHabitat(Area area)
    {
        if (!area.Assembly.AttachNext()) return;
        var instance = area.Staged;
        area.Assembly = null;
        ReplaceMount(area, instance);
        foreach (var shape in area.StagedColliders) shape.Disabled = false;
        area.StagedColliders = null;
        instance.Visible = area.RevealAfterAssembly;
        Register(area, instance);
    }

    private void Prepare(Area area, InstallOrigin origin)
    {
        if (_lighthouseAssets != null && area.AssetKey != null)
        {
            area.Prepared = ValidateScene(area, LighthouseAreaScene(area));
            if (area.Reader.State == VoyageSceneSlot.Phase.Prepared) area.Reader.Release();
            return;
        }
        var scene = area.Reader.Release();
        if (origin == InstallOrigin.SummitPreview) _previewLighthousePack = scene;
        else _nextInstall = _played + BetweenAreasSeconds;
        if (area == _summit) BeginLighthouseInstall(scene);
        else area.Prepared = ValidateScene(area, scene);
    }

    private void AttachStaged(Area area)
    {
        var instance = area.Staged;
        instance.SetMultiplayerAuthority(area.Mount.GetMultiplayerAuthority());
        area.Warmup.Dispose();
        area.Warmup = null;
        ReplaceMount(area, instance);
        Register(area, instance);
    }

    private static void ReplaceMount(Area area, Node3D instance)
    {
        var mount = area.Mount;
        var parent = mount.GetParent() ?? throw new InvalidOperationException($"Missing region parent for {area.NodePath}.");
        int index = mount.GetIndex();
        area.Staged = null;
        var name = mount.Name;
        parent.RemoveChild(mount);
        mount.QueueFree();
        instance.Name = name;
        if (instance.GetParent() == null) parent.AddChild(instance);
        parent.MoveChild(instance, index);
    }

    private void BeginLighthouseInstall(PackedScene scene)
    {
        if (_lighthouseAssets != null) throw new InvalidOperationException("The lighthouse is already being installed.");
        if (scene == null || scene.ResourcePath != LighthouseAssetsPath)
            throw new InvalidDataException($"Expected the prepared lighthouse assets at {LighthouseAssetsPath}.");
        _lighthouseAssets = scene.Instantiate<ResourcePreloader>();
        _station.AddChild(_lighthouseAssets);
    }

    private PackedScene LighthouseAreaScene(Area area) =>
        VoyageOpeningPlan.Require<PackedScene>(_lighthouseAssets, area.AssetKey);

    private void ReleaseLighthouseAssets()
    {
        if (_lighthouseAssets == null) return;
        foreach (var area in _lighthouseAreas)
            if (!area.Installed) return;
        _lighthouseAssets.QueueFree();
        _lighthouseAssets = null;
    }

    private void InstallImmediately(Area area, PackedScene packed, bool loadOpeningDetails = false)
    {
        var scene = ValidateScene(area, packed);
        var instance = _station.CreateRegion(area.Mount, scene, loadOpeningDetails)
            ?? throw new InvalidDataException($"Cannot install island area {area.Path}.");
        Register(area, instance);
    }

    private static PackedScene ValidateScene(Area area, PackedScene packed) => packed != null && packed.ResourcePath == area.Path
        ? packed : throw new InvalidDataException($"Cannot install island area {area.Path}.");

    private void Register(Area area, Node3D instance)
    {
        if (!instance.IsNodeReady()) throw new InvalidDataException($"Island area {area.NodePath} is unready.");
        _station.BindRegion(instance);
        area.Instance = instance;
        area.InstalledFrame = Engine.GetPhysicsFrames();
        area.Prepared = null;
        if (area == _summit)
        {
            _previewLighthousePack = null;
            ReplaceLandmark();
        }
        foreach (var dependent in _areas)
            if (dependent.Parent == area) Resolve(dependent);
        ReleaseLighthouseAssets();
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
        _reading = null;
        foreach (var area in _areas) DiscardStaged(tree, area);
    }

    private void DiscardStaged(SceneTree tree, Area area)
    {
        area.Warmup?.Dispose();
        area.Warmup = null;
        area.Assembly?.FreeUnattached();
        area.Assembly = null;
        area.StagedColliders = null;
        if (area.Staged is { } staged)
        {
            if (staged.GetParent() != null) staged.QueueFree();
            else RegionalStreamFrameBudget.Retire(tree, _station, RegionalStreamLane.StationRegion, staged);
        }
        area.Staged = null;
    }

    private void RetireStaged(Area area)
    {
        area.Warmup?.Dispose();
        area.Warmup = null;
        if (area.Staged is { } staged)
            RegionalStreamFrameBudget.Retire(_station.GetTree(), _station, RegionalStreamLane.StationRegion, staged);
        area.Staged = null;
    }
}
