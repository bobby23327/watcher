using Godot;
using System;
using System.Collections.Generic;

// Materials belong to one weather system, including the surfaces seen by its reflection cameras.
internal sealed class CloudShadowReceivers
{
    private const string LandLighting = "solar_land_light.gdshaderinc";
    private sealed class Finish(ShaderMaterial source)
    {
        internal readonly ShaderMaterial Source = source;
        // Wet cliff films are scene-owned and updated in place by the surf simulation.
        internal readonly ShaderMaterial Local = source.ResourceLocalToScene ? source : (ShaderMaterial)source.Duplicate();
        internal int Users;
    }
    private readonly record struct Slot(int Surface, Finish Finish, Material Previous);
    private readonly Dictionary<ShaderMaterial, Finish> _local = new();
    private readonly Dictionary<GeometryInstance3D, List<Slot>> _bound = new();
    private readonly Dictionary<StringName, Variant> _state = new();
    private readonly Dictionary<ShaderMaterial, Dictionary<StringName, Variant>> _materials = new();

    internal void Add(ShaderMaterial material)
    {
        if (_materials.ContainsKey(material)) return;
        _materials.Add(material, new());
        foreach (var (name, value) in _state) Apply(material, name, value);
    }

    internal void Set(StringName name, Variant value)
    {
        if (_state.TryGetValue(name, out var previous) && ShaderUniformValue.Same(previous, value))
        {
            value.Dispose();
            return;
        }
        _state[name] = value;
        foreach (var material in _materials.Keys) Apply(material, name, value);
        previous.Dispose();
    }

    private void Apply(ShaderMaterial material, StringName name, Variant value)
    {
        var originals = _materials[material];
        if (!originals.ContainsKey(name)) originals.Add(name, material.GetShaderParameter(name));
        material.SetShaderParameter(name, value);
    }

    private void Restore(ShaderMaterial material)
    {
        if (!_materials.Remove(material, out var originals)) return;
        foreach (var (name, original) in originals)
        {
            using var current = material.GetShaderParameter(name);
            if (ShaderUniformValue.Same(current, _state[name])) material.SetShaderParameter(name, original);
            original.Dispose();
        }
    }

    internal void Bind(GeometryInstance3D geometry)
    {
        if (_bound.ContainsKey(geometry)) return;
        var slots = new List<Slot>();
        if (geometry.MaterialOverride != null)
        {
            if (ForIsland(geometry.MaterialOverride) is not { } finish) return;
            slots.Add(new(-1, finish, geometry.MaterialOverride));
            geometry.MaterialOverride = finish.Local;
        }
        else if (geometry is MeshInstance3D { Mesh: not null } mesh)
            BindSurfaces(mesh, slots);
        if (slots.Count == 0) return;
        _bound.Add(geometry, slots);
    }

    internal void Remove(Node node)
    {
        if (node is not GeometryInstance3D geometry || !_bound.Remove(geometry, out var slots)) return;
        foreach (var slot in slots) Unbind(geometry, slot);
    }

    internal void Clear()
    {
        foreach (var geometry in new List<GeometryInstance3D>(_bound.Keys)) Remove(geometry);
        foreach (var material in new List<ShaderMaterial>(_materials.Keys)) Restore(material);
        foreach (var value in _state.Values) value.Dispose();
        _state.Clear();
    }

    private void BindSurfaces(MeshInstance3D mesh, List<Slot> slots)
    {
        for (int index = 0; index < mesh.Mesh.GetSurfaceCount(); index++)
        {
            if (ForIsland(mesh.GetActiveMaterial(index)) is not { } finish) continue;
            slots.Add(new(index, finish, mesh.GetSurfaceOverrideMaterial(index)));
            mesh.SetSurfaceOverrideMaterial(index, finish.Local);
        }
    }

    private Finish ForIsland(Material source)
    {
        if (source is not ShaderMaterial { Shader: { } shader } material) return null;
        if (!_local.TryGetValue(material, out var receiver))
        {
            if (!shader.Code.Contains(LandLighting, StringComparison.Ordinal)) return null;
            receiver = new Finish(material);
            _local[material] = _local[receiver.Local] = receiver;
            Add(receiver.Local);
        }
        receiver.Users++;
        return receiver;
    }

    private void Unbind(GeometryInstance3D geometry, Slot slot)
    {
        var (surface, finish, previous) = slot;
        if (surface < 0 && geometry.MaterialOverride == finish.Local)
            geometry.MaterialOverride = previous;
        else if (surface >= 0 && geometry is MeshInstance3D mesh && surface < mesh.GetSurfaceOverrideMaterialCount()
            && mesh.GetSurfaceOverrideMaterial(surface) == finish.Local)
            mesh.SetSurfaceOverrideMaterial(surface, previous);
        if (--finish.Users > 0) return;
        _local.Remove(finish.Source);
        _local.Remove(finish.Local);
        Restore(finish.Local);
    }
}
