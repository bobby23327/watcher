using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class CoastalWetReceivers : IDisposable
{
    private const string WetSurfaceShader = "coast_wet_surface.gdshaderinc";
    private const int GeometryOverride = -1;
    private static readonly StringName WetClock = "coastal_wet_clock";
    private static readonly StringName TideLevel = "coastal_tide_level";
    private static readonly StringName CoastFromWorld = "wet_coast_from_world";
    private readonly record struct Slot(MeshInstance3D Mesh, int Surface, Material Previous, ShaderMaterial Source, ShaderMaterial Wet);
    private readonly List<Slot> _slots = new();
    private readonly Dictionary<ShaderMaterial, ShaderMaterial> _materials = new();
    private readonly Dictionary<MeshInstance3D, Action> _bound = new();
    private readonly Node3D _station;
    private readonly Ocean _sea;
    private readonly Texture2D _events, _footprints, _wetHistory;
    private Transform3D _worldFromCoast;
    private float _clock;
    private float _tide;
    internal CoastalFoamRadiance Reflections { get; } = new();

    internal CoastalWetReceivers(Node3D station, Ocean sea, Texture2D events, Texture2D footprints, Texture2D wetHistory)
    {
        _station = station;
        _sea = sea;
        _events = events;
        _footprints = footprints;
        _wetHistory = wetHistory;
        _worldFromCoast = sea.GlobalTransform;
        _tide = sea.TideLevel;
        Reflections.SetFrame(_worldFromCoast);
        Refresh();
    }

    internal void Refresh()
    {
        HashSet<MeshInstance3D> receivers = new();
        foreach (var group in new[] { "detail_basalt", "coastal_wet_receiver", WaveBarrierGeometry.BarrierGroup })
        foreach (var root in _station.GetTree().GetNodesInGroup(group))
        {
            if (!_station.IsAncestorOf(root)) continue;
            if (root is MeshInstance3D mesh) receivers.Add(mesh);
            foreach (MeshInstance3D child in root.FindChildren("*", "MeshInstance3D", true, false)) receivers.Add(child);
        }
        foreach (var mesh in _bound.Keys.Where(mesh => !receivers.Contains(mesh)).ToArray()) Release(mesh);
        foreach (var mesh in receivers) Bind(mesh);
    }

    private void Bind(MeshInstance3D mesh)
    {
        if (_bound.ContainsKey(mesh) || mesh.Mesh == null) return;
        int before = _slots.Count;
        if (mesh.MaterialOverride != null)
            BindSlot(mesh, GeometryOverride, mesh.MaterialOverride, mesh.MaterialOverride);
        else
            for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++)
                BindSlot(mesh, i, mesh.GetActiveMaterial(i), mesh.GetSurfaceOverrideMaterial(i));
        if (_slots.Count == before) return;
        void Exiting() => Release(mesh);
        _bound.Add(mesh, Exiting);
        mesh.TreeExiting += Exiting;
    }

    private void BindSlot(MeshInstance3D mesh, int surface, Material source, Material previous)
    {
        if (source is not ShaderMaterial { Shader: { } shader } material ||
            !shader.Code.Contains(WetSurfaceShader, StringComparison.Ordinal)) return;
        if (!_materials.TryGetValue(material, out var wet))
        {
            wet = (ShaderMaterial)material.Duplicate();
            wet.ResourceLocalToScene = true;
            wet.SetShaderParameter("coastal_impacts", _events);
            wet.SetShaderParameter("coastal_wet_history", _wetHistory);
            wet.SetShaderParameter("coastal_footprints", _footprints);
            wet.SetShaderParameter(CoastFromWorld, _worldFromCoast.AffineInverse());
            wet.SetShaderParameter(WetClock, _clock);
            wet.SetShaderParameter(TideLevel, _tide);
            wet.SetShaderParameter("coastal_wet_enabled", true);
            Reflections.Add(wet);
            _materials.Add(material, wet);
        }
        _slots.Add(new(mesh, surface, previous, material, wet));
        if (surface == GeometryOverride) mesh.MaterialOverride = wet;
        else mesh.SetSurfaceOverrideMaterial(surface, wet);
    }

    internal void Advance(float clock)
    {
        var transform = _sea.GlobalTransform;
        bool moved = transform != _worldFromCoast;
        if (moved) Reflections.SetFrame(transform);
        float tide = _sea.TideLevel;
        if (!moved && _clock == clock && tide == _tide) return;
        foreach (var wet in _materials.Values)
        {
            wet.SetShaderParameter(WetClock, clock);
            if (tide != _tide) wet.SetShaderParameter(TideLevel, tide);
            if (moved) wet.SetShaderParameter(CoastFromWorld, transform.AffineInverse());
        }
        _worldFromCoast = transform;
        _clock = clock;
        _tide = tide;
    }

    private void Release(MeshInstance3D mesh)
    {
        mesh.TreeExiting -= _bound[mesh];
        _bound.Remove(mesh);
        for (int i = _slots.Count - 1; i >= 0; i--)
        {
            var (owner, surface, previous, source, wet) = _slots[i];
            if (owner != mesh) continue;
            if (surface == GeometryOverride && mesh.MaterialOverride == wet) mesh.MaterialOverride = previous;
            else if (surface >= 0 && surface < mesh.GetSurfaceOverrideMaterialCount() &&
                     mesh.GetSurfaceOverrideMaterial(surface) == wet) mesh.SetSurfaceOverrideMaterial(surface, previous);
            _slots.RemoveAt(i);
            if (!_slots.Any(slot => slot.Source == source))
            {
                Reflections.Remove(wet);
                _materials.Remove(source);
            }
        }
    }

    public void Dispose()
    {
        foreach (var mesh in _bound.Keys.ToArray()) Release(mesh);
        Reflections.Dispose();
    }
}
