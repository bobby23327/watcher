using Godot;
using System;
using System.Collections.Generic;

public partial class ShoalIslandCoast : Node3D, IVoyageBatchedScene
{
    private const float TideSyncIntervalSeconds = 0.15f;
    private const float WindSyncIntervalSeconds = 0.25f;
    private const float TidePublishEpsilonMeters = 0.004f;
    private const float StormNetTravelMeters = 0.24f;
    private const float StormGrassTravelMeters = 0.25f;
    private static readonly StringName TideUniform = "tide_level";

    private static readonly NodePath[] CandidateBranches =
    [
        new("TerrainCollision"),
        new("WreckageCollision"),
        new("TerrainSections/NW"),
        new("TerrainSections/NE"),
        new("TerrainSections/SW"),
        new("TerrainSections/SE"),
        new("DeepShelfSkirt"),
        new("WreckageSections/NW"),
        new("WreckageSections/NE"),
        new("WreckageSections/SW"),
        new("WreckageSections/SE"),
        new("StrandlineMicro"),
        new("DuneVegetation"),
        // TerrainSkylight must enter after all TerrainSections/* quadrants so its receivers resolve.
        new("TerrainSkylight"),
        new("GullColony"),
    ];

    private readonly List<ShaderMaterial> _tidalMaterials = [];
    private readonly List<GeometryInstance3D> _netWindTargets = [];
    private readonly List<GeometryInstance3D> _grassWindTargets = [];
    private Ocean _ocean;
    private Weather _weather;
    private float _tideTimer;
    private float _windTimer;
    private float _lastTide = float.NaN;
    private float? _previewTide;
    private bool _assembling;
    private bool _bound;

    public override void _Ready()
    {
        if (!_assembling) BindRuntimeTargets();
    }

    public override void _ExitTree()
    {
        _tidalMaterials.Clear();
        _netWindTargets.Clear();
        _grassWindTargets.Clear();
        _ocean = null;
        _weather = null;
        _lastTide = float.NaN;
        _bound = false;
    }

    VoyageSceneAssembly IVoyageBatchedScene.BeginAssembly()
    {
        _assembling = true;
        var present = new List<NodePath>(CandidateBranches.Length);
        foreach (var path in CandidateBranches)
            if (GetNodeOrNull(path) != null) present.Add(path);
        return new(this, present.ToArray(), CompleteAssembly);
    }

    public void ApplyTideForPreview(float tideMeters)
    {
        if (!float.IsFinite(tideMeters)) throw new ArgumentOutOfRangeException(nameof(tideMeters));
        _previewTide = tideMeters;
        PublishTide(tideMeters, force: true);
    }

    public override void _Process(double delta)
    {
        if (!_bound) return;
        float dt = (float)delta;
        _tideTimer += dt;
        if (_tideTimer >= TideSyncIntervalSeconds)
        {
            _tideTimer = 0f;
            SyncTide();
        }
        _windTimer += dt;
        if (_windTimer >= WindSyncIntervalSeconds)
        {
            _windTimer = 0f;
            SyncWind();
        }
    }

    private void CompleteAssembly()
    {
        _assembling = false;
        BindRuntimeTargets();
    }

    private void BindRuntimeTargets()
    {
        if (_bound) return;
        _tidalMaterials.Clear();
        _netWindTargets.Clear();
        _grassWindTargets.Clear();
        var seen = new HashSet<ShaderMaterial>();
        CollectTargets(this, seen);
        ResolveEnvironmentNodes();
        _bound = true;
        SyncTide();
        SyncWind();
    }

    private void CollectTargets(Node node, HashSet<ShaderMaterial> seen)
    {
        if (node is GeometryInstance3D geometry)
        {
            RegisterMaterial(geometry.MaterialOverride as ShaderMaterial, seen);
            if (geometry is MeshInstance3D { Mesh: { } mesh })
                CollectMeshMaterials(geometry, mesh, seen);
            else if (geometry is MultiMeshInstance3D { Multimesh.Mesh: { } multiMesh })
                CollectMeshMaterials(geometry, multiMesh, seen);
            RegisterWindTarget(geometry);
        }
        foreach (var child in node.GetChildren()) CollectTargets(child, seen);
    }

    private void CollectMeshMaterials(GeometryInstance3D geometry, Mesh mesh, HashSet<ShaderMaterial> seen)
    {
        var meshInstance = geometry as MeshInstance3D;
        for (int i = 0; i < mesh.GetSurfaceCount(); i++)
        {
            var mat = meshInstance != null ? meshInstance.GetActiveMaterial(i) : mesh.SurfaceGetMaterial(i);
            RegisterMaterial(mat as ShaderMaterial, seen);
        }
    }

    private void RegisterMaterial(ShaderMaterial material, HashSet<ShaderMaterial> seen)
    {
        if (material?.Shader == null || !seen.Add(material)) return;
        if (material.Shader.Code.Contains("tide_level", StringComparison.Ordinal))
            _tidalMaterials.Add(material);
    }

    private void RegisterWindTarget(GeometryInstance3D geometry)
    {
        if (geometry.IsInGroup("shoal_wind_net")) _netWindTargets.Add(geometry);
        else if (geometry.IsInGroup("shoal_wind_grass")) _grassWindTargets.Add(geometry);
    }

    private void ResolveEnvironmentNodes()
    {
        var root = GetTree()?.Root;
        if (root == null) return;
        _ocean = FindNode<Ocean>(root);
        _weather = FindNode<Weather>(root);
    }

    private static T FindNode<T>(Node root) where T : Node
    {
        if (root is T match) return match;
        foreach (var child in root.GetChildren())
            if (FindNode<T>(child) is { } found) return found;
        return null;
    }

    private void SyncTide()
    {
        if (_previewTide.HasValue)
        {
            PublishTide(_previewTide.Value, force: false);
            return;
        }
        if (_ocean == null || !GodotObject.IsInstanceValid(_ocean)) ResolveEnvironmentNodes();
        if (_ocean == null) return;
        PublishTide(_ocean.TideLevel, force: false);
    }

    private void PublishTide(float tide, bool force)
    {
        if (!force && float.IsFinite(_lastTide) && Mathf.Abs(tide - _lastTide) < TidePublishEpsilonMeters) return;
        _lastTide = tide;
        for (int i = 0; i < _tidalMaterials.Count; i++)
            _tidalMaterials[i].SetShaderParameter(TideUniform, tide);
    }

    private void SyncWind()
    {
        if (_netWindTargets.Count == 0 && _grassWindTargets.Count == 0) return;
        if (_weather == null || !GodotObject.IsInstanceValid(_weather)) ResolveEnvironmentNodes();
        var wind = _weather != null ? _weather.WindAt(GlobalPosition) : HorizontalWind.SeaBreeze;
        for (int i = 0; i < _netWindTargets.Count; i++)
            wind.Bend(_netWindTargets[i], StormNetTravelMeters);
        for (int i = 0; i < _grassWindTargets.Count; i++)
            wind.Bend(_grassWindTargets[i], StormGrassTravelMeters);
    }
}
