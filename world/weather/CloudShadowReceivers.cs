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
    private sealed record GeometryBinding(List<Slot> Slots, Action Exiting);
    private enum Scope { All, Land }
    private readonly record struct Uniform(Scope Scope, Variant Value);
    private sealed class Binding(Scope scope)
    {
        internal readonly Scope Scope = scope;
        internal readonly Dictionary<StringName, Variant> Originals = new();
    }
    private readonly Dictionary<ShaderMaterial, Finish> _local = new();
    private readonly Dictionary<GeometryInstance3D, GeometryBinding> _bound = new();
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
        bool alive = GodotObject.IsInstanceValid(material);
        foreach (var (name, original) in binding.Originals)
        {
            if (alive) RestoreUniform(material, name, original);
            original.Dispose();
        }
    }

    private void RestoreUniform(ShaderMaterial material, StringName name, Variant original)
    {
        using var current = material.GetShaderParameter(name);
        if (!ShaderUniformValue.Same(current, _state[name].Value)) return;
        material.SetShaderParameter(name, original);
        CloudShaderSource.RecordShadowReceiver(material, name, original);
    }

    internal void Bind(GeometryInstance3D geometry)
    {
        if (_bound.ContainsKey(geometry)) return;
        var slots = new List<Slot>();
        var material = geometry.MaterialOverride;
        if (material != null)
        {
            if (ForIsland(material) is not { } finish) return;
            slots.Add(new(-1, finish, material));
            geometry.MaterialOverride = finish.Local;
        }
        else if (geometry is MeshInstance3D instance && instance.Mesh is { } mesh)
            BindSurfaces(instance, mesh, slots);
        if (slots.Count == 0) return;
        // Restore while the receiver is still in the tree and its scripted geometry can be marshalled.
        Action exiting = () => Remove(geometry);
        _bound.Add(geometry, new(slots, exiting));
        geometry.TreeExiting += exiting;
    }

    internal void Remove(Node node)
    {
        if (node is not GeometryInstance3D geometry || !_bound.Remove(geometry, out var binding)) return;
        bool alive = GodotObject.IsInstanceValid(geometry);
        if (alive) geometry.TreeExiting -= binding.Exiting;
        foreach (var slot in binding.Slots) Unbind(alive ? geometry : null, slot);
    }

    internal void Clear()
    {
        foreach (var geometry in new List<GeometryInstance3D>(_bound.Keys)) Remove(geometry);
        foreach (var material in new List<ShaderMaterial>(_materials.Keys)) Restore(material);
        foreach (var uniform in _state.Values) uniform.Value.Dispose();
        _state.Clear();
    }

    private void BindSurfaces(MeshInstance3D instance, Mesh mesh, List<Slot> slots)
    {
        int surfaces = mesh.GetSurfaceCount();
        for (int index = 0; index < surfaces; index++)
        {
            var previous = instance.GetSurfaceOverrideMaterial(index);
            if (ForIsland(previous ?? mesh.SurfaceGetMaterial(index)) is not { } finish) continue;
            slots.Add(new(index, finish, previous));
            instance.SetSurfaceOverrideMaterial(index, finish.Local);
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
        if (surface < 0 && geometry != null && geometry.MaterialOverride == finish.Local)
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
