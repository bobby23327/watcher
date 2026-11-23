using Godot;
using System;
using System.Collections.Generic;

internal interface IEnvironmentPlayback
{
    float EnvironmentRate { set; }
}

internal sealed class EnvironmentPlayback
{
    private static readonly StringName SecondsUniform = "environment_seconds";
    private readonly Node _root;
    private readonly HashSet<IEnvironmentPlayback> _actors = new();
    private readonly HashSet<GeometryInstance3D> _animated = new();
    private readonly HashSet<Node> _added = new();
    private readonly Dictionary<Shader, bool> _shaders = new();
    private float _rate;
    private double _seconds;

    internal EnvironmentPlayback(Node root, float rate)
    {
        _root = root;
        _rate = rate;
        Register(root);
        foreach (var child in root.FindChildren("*", "", true, false)) Register(child);
        root.GetTree().NodeAdded += OnAdded;
        root.GetTree().NodeRemoved += OnRemoved;
    }

    internal void Detach(SceneTree tree)
    {
        tree.NodeAdded -= OnAdded;
        tree.NodeRemoved -= OnRemoved;
    }

    private void OnAdded(Node node)
    {
        if ((node is IEnvironmentPlayback || node is GeometryInstance3D) && _root.IsAncestorOf(node))
            _added.Add(node);
    }

    private void OnRemoved(Node node)
    {
        _added.Remove(node);
        if (node is IEnvironmentPlayback actor) _actors.Remove(actor);
        if (node is GeometryInstance3D geometry) _animated.Remove(geometry);
    }

    internal void SetRate(float rate)
    {
        _rate = rate;
        foreach (var actor in _actors) actor.EnvironmentRate = rate;
    }

    internal void Advance(double elapsed)
    {
        // Procedural meshes may only acquire their materials after they enter the scene.
        foreach (var node in _added) Register(node);
        _added.Clear();
        if (elapsed == 0) return;
        _seconds += elapsed;
        foreach (var geometry in _animated)
            geometry.SetInstanceShaderParameter(SecondsUniform, (float)_seconds);
    }

    private void Register(Node node)
    {
        if (node is IEnvironmentPlayback actor)
        {
            _actors.Add(actor);
            actor.EnvironmentRate = _rate;
        }
        if (node is GeometryInstance3D geometry && UsesClock(geometry))
        {
            _animated.Add(geometry);
            geometry.SetInstanceShaderParameter(SecondsUniform, (float)_seconds);
        }
    }

    private bool UsesClock(GeometryInstance3D geometry)
    {
        if (geometry.MaterialOverride != null) return UsesClock(geometry.MaterialOverride);
        if (geometry is MeshInstance3D { Mesh: not null } model)
            for (int i = 0; i < model.Mesh.GetSurfaceCount(); i++)
                if (UsesClock(model.GetActiveMaterial(i))) return true;
        if (geometry is MultiMeshInstance3D batch && batch.Multimesh?.Mesh is Mesh mesh)
            for (int i = 0; i < mesh.GetSurfaceCount(); i++)
                if (UsesClock(mesh.SurfaceGetMaterial(i))) return true;
        return false;
    }

    private bool UsesClock(Material material)
    {
        if (material is not ShaderMaterial { Shader: { } shader }) return false;
        if (!_shaders.TryGetValue(shader, out bool usesClock))
            _shaders.Add(shader, usesClock = shader.Code.Contains("environment_time.gdshaderinc", StringComparison.Ordinal));
        return usesClock;
    }
}
