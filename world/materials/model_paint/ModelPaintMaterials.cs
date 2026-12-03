using Godot;
using System;
using System.Collections.Generic;

// RenderingServer keeps all the material uniform values on the existing material RID when its shader changes.
internal sealed class ModelPaintMaterials : IDisposable
{
    private readonly record struct EmptySlot(Mesh Mesh, int Surface);
    private readonly Dictionary<Material, ModelPaintBinding> _bindings = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<EmptySlot, int> _emptyUsers = new();
    private readonly HashSet<ModelPaintBinding> _changed = new();
    private readonly List<ModelPaintBinding> _standards = new();
    private int _standardCursor;
    private readonly ModelPaintPrograms _programs = new();
    private ShaderMaterial _default;
    internal ShaderMaterial Default => _default ??= new ShaderMaterial
    {
        Shader = GD.Load<Shader>("res://world/materials/model_paint/empty_surface.gdshader") ??
            throw new InvalidOperationException("The Forward+ empty-surface material is missing.")
    };

    internal ModelPaintPrograms.Retention CreateProgramRetention() => new(_programs);

    internal void RetainBoundProgram(Material source, ModelPaintPrograms.Retention retention) =>
        retention.Retain(_bindings[source].Program);

    internal void Retain(ModelPaintGeometry.Use use)
    {
        if (!_bindings.TryGetValue(use.Source, out var binding))
        {
            binding = new ModelPaintBinding(use.Source, _programs, changed => _changed.Add(changed));
            _bindings.Add(use.Source, binding);
            if (use.Source is BaseMaterial3D) _standards.Add(binding);
        }
        binding.AddUse(use.SkinUv);
        if (use.EmptyMesh == null) return;
        var slot = new EmptySlot(use.EmptyMesh, use.Slot);
        int count = _emptyUsers.GetValueOrDefault(slot);
        if (count == 0) RenderingServer.MeshSurfaceSetMaterial(slot.Mesh.GetRid(), slot.Surface, use.Source.GetRid());
        _emptyUsers[slot] = count + 1;
    }

    internal void Release(ModelPaintGeometry.Use use)
    {
        if (use.EmptyMesh != null) ReleaseEmpty(new(use.EmptyMesh, use.Slot));
        var binding = _bindings[use.Source];
        if (binding.RemoveUse(use.SkinUv) != 0) return;
        binding.Dispose();
        _changed.Remove(binding);
        if (use.Source is BaseMaterial3D) _standards.Remove(binding);
        _bindings.Remove(use.Source);
    }

    private void ReleaseEmpty(EmptySlot slot)
    {
        if (--_emptyUsers[slot] > 0) return;
        _emptyUsers.Remove(slot);
        if (GodotObject.IsInstanceValid(slot.Mesh) && slot.Surface < slot.Mesh.GetSurfaceCount()
            && slot.Mesh.SurfaceGetMaterial(slot.Surface) == null)
            RenderingServer.MeshSurfaceSetMaterial(slot.Mesh.GetRid(), slot.Surface, default);
    }

    internal void RefreshChanged()
    {
        foreach (var binding in _changed) binding.Refresh();
        _changed.Clear();
        // Several native flags (e.g. texture filter) regenerate the shader without emitting Changed.
        const int standardChecksPerFrame = 2;
        for (int i = 0; i < Math.Min(standardChecksPerFrame, _standards.Count); i++)
        {
            if (_standardCursor >= _standards.Count) _standardCursor = 0;
            _standards[_standardCursor++].PollStandard();
        }
    }

    public void Dispose()
    {
        foreach (var binding in _bindings.Values) binding.Dispose();
        _bindings.Clear();
        _standards.Clear();
        _changed.Clear();
        if (GodotObject.IsInstanceValid(_default)) _default.Dispose();
        _default = null;
    }
}
