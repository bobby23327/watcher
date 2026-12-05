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
    private enum Scope { All, Land }
    private readonly record struct Uniform(Scope Scope, Variant Value);
    private sealed class Binding(Scope scope)
    {
        internal readonly Scope Scope = scope;
        internal readonly Dictionary<StringName, Variant> Originals = new();
    }
    private readonly Dictionary<ShaderMaterial, Finish> _local = new();
    private readonly Dictionary<GeometryInstance3D, List<Slot>> _bound = new();
    private readonly Dictionary<StringName, Uniform> _state = new();
    private readonly Dictionary<ShaderMaterial, Binding> _materials = new();

    internal void Add(ShaderMaterial material) => Register(material, Scope.All);
    internal void Remove(ShaderMaterial material) => Restore(material);

    private void Register(ShaderMaterial material, Scope scope)
    {
        if (_materials.ContainsKey(material)) return;
        var binding = new Binding(scope);
        _materials.Add(material, binding);
        foreach (var (name, uniform) in _state)
            if (Applies(binding, uniform)) Apply(material, binding, name, uniform.Value);
    }

    internal void Set(StringName name, Variant value) => SetUniform(name, new(Scope.All, value));

    internal void SetLand(StringName name, Variant value) => SetUniform(name, new(Scope.Land, value));

    private void SetUniform(StringName name, Uniform uniform)
    {
        if (_state.TryGetValue(name, out var previous))
        {
            if (previous.Scope != uniform.Scope)
            {
                uniform.Value.Dispose();
                throw new InvalidOperationException($"Receiver scope changed for {name}.");
            }
            if (ShaderUniformValue.Same(previous.Value, uniform.Value))
            {
                uniform.Value.Dispose();
                return;
            }
        }
        _state[name] = uniform;
        foreach (var (material, binding) in _materials)
            if (Applies(binding, uniform)) Apply(material, binding, name, uniform.Value);
        previous.Value.Dispose();
    }

    private static bool Applies(Binding binding, Uniform uniform) => uniform.Scope == Scope.All || binding.Scope == Scope.Land;

    private static void Apply(ShaderMaterial material, Binding binding, StringName name, Variant value)
    {
        var originals = binding.Originals;
        if (!originals.ContainsKey(name)) originals.Add(name, material.GetShaderParameter(name));
        material.SetShaderParameter(name, value);
        CloudShaderSource.RecordShadowReceiver(material, name, value);
    }

    private void Restore(ShaderMaterial material)
    {
        if (!_materials.Remove(material, out var binding)) return;
        foreach (var (name, original) in binding.Originals)
        {
            using var current = material.GetShaderParameter(name);
            if (ShaderUniformValue.Same(current, _state[name].Value))
            {
                material.SetShaderParameter(name, original);
                CloudShaderSource.RecordShadowReceiver(material, name, original);
            }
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
        foreach (var uniform in _state.Values) uniform.Value.Dispose();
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
            Register(receiver.Local, Scope.Land);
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
