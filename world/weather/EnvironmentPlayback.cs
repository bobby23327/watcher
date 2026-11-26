using Godot;
using System;
using System.Collections.Generic;

internal interface IEnvironmentPlayback
{
    float EnvironmentRate { set; }
}

internal sealed class EnvironmentPlayback : IDisposable
{
    private static readonly StringName SecondsUniform = "environment_seconds";
    private readonly ScopedSceneNodes _nodes;
    private readonly HashSet<IEnvironmentPlayback> _actors = new();
    private readonly HashSet<GeometryInstance3D> _animated = new();
    private readonly Dictionary<Shader, bool> _shaders = new();
    private float _rate;

    internal double Seconds { get; private set; }

    internal EnvironmentPlayback(Node root, float rate, double seconds)
    {
        _rate = rate;
        Seconds = seconds;
        _nodes = new ScopedSceneNodes(root, node => node is IEnvironmentPlayback or GeometryInstance3D, Register, OnRemoved);
    }

    public void Dispose()
    {
        _nodes.Dispose();
        _actors.Clear();
        _animated.Clear();
        _shaders.Clear();
    }

    private void OnRemoved(Node node)
    {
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
        _nodes.Flush();
        if (elapsed == 0) return;
        SetSeconds(Seconds + elapsed);
    }

    internal void SetSeconds(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0d) throw new ArgumentOutOfRangeException(nameof(seconds));
        Seconds = seconds;
        foreach (var geometry in _animated)
            geometry.SetInstanceShaderParameter(SecondsUniform, (float)Seconds);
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
            geometry.SetInstanceShaderParameter(SecondsUniform, (float)Seconds);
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
