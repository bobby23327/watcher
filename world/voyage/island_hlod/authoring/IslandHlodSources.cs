#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal enum IslandHlodTier { Far, Mid }
internal enum IslandHlodPart { Land, Tower, Instruments, Harbour, Crossing, Structures, Marker, Reflection }

internal sealed record IslandHlodSelection(Node3D Scene, string Path, IslandHlodPart Part)
{
    internal Node3D Node => Scene.GetNodeOrNull<Node3D>(Path)
        ?? throw new InvalidDataException($"Missing HLOD source {Scene.SceneFilePath}:{Path}.");
}

internal sealed class IslandHlodSources(Window root) : IDisposable
{
    private const string Watch = "res://world/island/";
    private const string Legacy = "res://world/voyage/legacy_watch/";
    private const string Kittiwake = "res://world/voyage/island/";
    private const string Shoals = "res://world/voyage/shoals/";
    private readonly List<Node3D> _instances = [];

    internal IEnumerable<IslandHlodSelection> For(string island, IslandHlodTier tier) => island switch
    {
        "watch_station" => WatchStation(tier),
        "legacy_watch" => LegacyWatch(tier),
        "kittiwake" => KittiwakeIsland(tier),
        "spit_shoal" or "wrack_cove" or "shoal_atoll" => ShoalIsland(island, tier),
        _ => throw new ArgumentOutOfRangeException(nameof(island), island, "Unknown island bake."),
    };

    private IEnumerable<IslandHlodSelection> WatchStation(IslandHlodTier tier)
    {
        var island = (WindowStationIsland)Open(Watch + "window_station/window_island.tscn");
        root.AddChild(island);
        var tower = Open("res://world/lighthouse/lighthouse.tscn");
        tower.Transform = island.Transform * island.TowerPose;
        var harbour = Open(Watch + "window_facilities/harbour.tscn");
        var instruments = Open(Watch + "window_facilities/instruments.tscn");
        return Select(island, IslandHlodPart.Land, "Geology")
            .Concat(Select(island, IslandHlodPart.Crossing, "StationStructures/SteelGorgeBridge", "StationStructures/BridgeDeck"))
            .Concat(Select(island, IslandHlodPart.Harbour, "StationStructures/StationWalk"))
            .Concat(Select(harbour, IslandHlodPart.Harbour, "DieselStation/Powerhouse", "HydrophoneCantilever/AFrame"))
            .Concat(Select(instruments, IslandHlodPart.Instruments, "CalibrationNeedle/RivetedMast", "CalibrationNeedle/CalibrationHead",
                "CalibrationNeedle/WindCups", "WeatherShelter/WindRecorder", "AcousticMirror"))
            .Concat(Tower(tower, ".", tier));
    }

    private IEnumerable<IslandHlodSelection> LegacyWatch(IslandHlodTier tier)
    {
        var near = Open(Legacy + "coast.tscn");
        var facilities = Open(Legacy + "facilities.tscn");
        var bridge = OpenLegacyBridge();
        var exterior = Select(near, IslandHlodPart.Land, "BasaltIsland/ColumnarBasalt",
                "BasaltIsland/Satellite/ShatteredBasalt", "BasaltIsland/MeadowTurf/Caps",
                "BasaltIsland/Littoral/BasaltTalus", "BasaltIsland/LighthouseApron")
            .Concat(Select(bridge, IslandHlodPart.Crossing, "."))
            .Concat(Select(near, IslandHlodPart.Crossing, "BasaltIsland/BridgeApproach"))
            .Concat(Tower(facilities, "LighthouseSite/Lighthouse", tier))
            .Concat(Select(facilities, IslandHlodPart.Harbour, "Harbour/SupplyJetty", "Harbour/DieselStation/Powerhouse"))
            .Concat(Select(facilities, IslandHlodPart.Instruments, "Instruments/CalibrationNeedle/RivetedMast",
                "Instruments/CalibrationNeedle/CalibrationHead", "Instruments/CalibrationNeedle/WindCups",
                "Instruments/WeatherShelter", "Instruments/AcousticMirror"));
        if (tier == IslandHlodTier.Mid) return exterior;
        var oldProxy = Open(Legacy + "proxy.tscn");
        var beacon = Open(Legacy + "terrain/proxy_details_source.tscn");
        return exterior.Concat(Select(oldProxy, IslandHlodPart.Reflection, "RockAndBridgeSilhouette", "Structures"))
            .Concat(Select(beacon, IslandHlodPart.Marker, "Lantern"));
    }

    private Node3D OpenLegacyBridge()
    {
        var bridge = (CoastalRopeBridge)Open(Legacy + "terrain/rope_bridge.tscn");
        bridge.BatchDeckVisuals = false;
        root.AddChild(bridge);
        bridge.AddChild(IslandHlodLegacyRig.Make(bridge));
        return bridge;
    }

    private IEnumerable<IslandHlodSelection> KittiwakeIsland(IslandHlodTier tier)
    {
        var coast = Open(Kittiwake + "kittiwake_coast.tscn");
        var lookout = Open(Kittiwake + "kittiwake_lookout.tscn");
        var exterior = Select(coast, IslandHlodPart.Land, "BakedCoastalRelief")
            .Concat(Select(coast, IslandHlodPart.Harbour, "TimberLanding"))
            .Concat(Select(lookout, IslandHlodPart.Tower, "StonePlinth", "SignalHouseBack", "GabledRedRoof",
                "GabledRedRoofLeeward", "SignalPole", "SignalBeam", "SignalJamb0", "SignalJamb2", "NorthWing0",
                "NorthWing2", "DoorTrim0", "DoorTrim2", "RoofFinish0", "RoofFinish2", "DoorHeader", "ThresholdStep"));
        if (tier == IslandHlodTier.Mid) return exterior;
        var proxy = Open(Kittiwake + "kittiwake_proxy.tscn");
        return exterior.Concat(Select(proxy, IslandHlodPart.Reflection, "Silhouette", "StonePlinth", "SignalHouseBack",
                "GabledRedRoof", "GabledRedRoofLeeward"))
            .Concat(Select(proxy, IslandHlodPart.Marker, "SignalLamp"));
    }

    private IEnumerable<IslandHlodSelection> ShoalIsland(string id, IslandHlodTier tier)
    {
        var coast = Open($"{Shoals}{id}/{id}_coast.tscn");
        var part = tier == IslandHlodTier.Far || id == "shoal_atoll" ? IslandHlodPart.Land : IslandHlodPart.Harbour;
        return Select(coast, IslandHlodPart.Land, "TerrainSections")
            .Concat(Select(coast, part, "WreckageSections"));
    }

    private static IEnumerable<IslandHlodSelection> Tower(Node3D scene, string path, IslandHlodTier tier)
    {
        var tower = scene.GetNode<Node3D>(path);
        LoadDetail(tower, "EntryPorch");
        if (tier == IslandHlodTier.Mid)
        {
            LoadDetail(tower, "Shaft/StudyWindow");
            LoadDetail(tower, "Shaft/ServiceWindows");
        }
        return Select(tower, IslandHlodPart.Tower, "Shaft", "IronGallery", "LanternRoom", "EntryPorch");
    }

    private static void LoadDetail(Node3D tower, string path)
    {
        if (tower.GetNodeOrNull<StationDetailModel>(path) is { } model) model.LoadImmediately();
    }

    private static IEnumerable<IslandHlodSelection> Select(Node3D scene, IslandHlodPart part, params string[] paths)
        => paths.Select(path => new IslandHlodSelection(scene, path, part));

    private Node3D Open(string path)
    {
        var packed = GD.Load<PackedScene>(path) ?? throw new FileNotFoundException("Island HLOD source scene is missing.", path);
        var scene = packed.Instantiate<Node3D>();
        _instances.Add(scene);
        if (scene is LegacyWatchCoast legacy) legacy.PopulateBakedSections();
        return scene;
    }

    public void Dispose()
    {
        foreach (var scene in _instances) scene.Free();
        _instances.Clear();
    }
}
#endif
