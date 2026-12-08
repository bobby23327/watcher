using Godot;
using System;
using System.Collections.Generic;

// RenderingServer keeps all the material uniform values on the existing material RID when its shader changes.
internal sealed class ModelPaintMaterials : IDisposable
{
    internal enum ReleaseMode { Restore, Retire }

    private readonly record struct EmptySlot(Mesh Mesh, int Surface);
    private readonly Dictionary<Material, ModelPaintBinding> _bindings = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<EmptySlot, int> _emptyUsers = new();
    private readonly LinkedList<Material> _retirements = new();
    private readonly Dictionary<Material, LinkedListNode<Material>> _pending = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ModelPaintBinding> _changed = new();
    private readonly List<ModelPaintBinding> _standards = new();
    private int _standardCursor;
    private readonly ModelPaintPrograms _programs = new();
    private ShaderMaterial _default;
    internal int PendingRetirements => _retirements.Count;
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
        FindOrReactivate(use.Source).AddUse(use.SkinUv);
        if (use.EmptyMesh == null) return;
        var slot = new EmptySlot(use.EmptyMesh, use.Slot);
        int count = _emptyUsers.GetValueOrDefault(slot);
        if (count == 0) RenderingServer.MeshSurfaceSetMaterial(slot.Mesh.GetRid(), slot.Surface, use.Source.GetRid());
        _emptyUsers[slot] = count + 1;
    }

    private ModelPaintBinding FindOrReactivate(Material source)
    {
        if (_bindings.TryGetValue(source, out var binding))
        {
            if (!_pending.Remove(source, out var retired)) return binding;
            _retirements.Remove(retired);
        }
        else
        {
            binding = new ModelPaintBinding(source, _programs, MarkChanged);
            _bindings.Add(source, binding);
        }
        if (source is BaseMaterial3D)
        {
            binding.StandardIndex = _standards.Count;
            _standards.Add(binding);
        }
        return binding;
    }

    private void MarkChanged(ModelPaintBinding binding)
    {
        if (binding.InUse) _changed.Add(binding);
    }

    internal void Release(ModelPaintGeometry.Use use, ReleaseMode mode)
    {
        if (use.EmptyMesh != null) ReleaseEmpty(new(use.EmptyMesh, use.Slot));
        var binding = _bindings[use.Source];
        if (binding.RemoveUse(use.SkinUv) != 0) return;
        _changed.Remove(binding);
        if (binding.StandardIndex >= 0) RemoveStandard(binding);
        if (mode == ReleaseMode.Retire && binding.Program?.Shader != null)
            _pending.Add(use.Source, _retirements.AddLast(use.Source));
        else Restore(use.Source);
    }

    private void RemoveStandard(ModelPaintBinding binding)
    {
        int index = binding.StandardIndex;
        int last = _standards.Count - 1;
        if (index != last)
        {
            var moved = _standards[last];
            _standards[index] = moved;
            moved.StandardIndex = index;
            if (_standardCursor == last) _standardCursor = index;
        }
        _standards.RemoveAt(last);
        binding.StandardIndex = -1;
    }

    internal void RetireOne()
    {
        if (_retirements.First is not { } next) return;
        _retirements.RemoveFirst();
        _pending.Remove(next.Value);
        Restore(next.Value);
    }

    internal void RestoreRetirements()
    {
        while (_retirements.Count != 0) RetireOne();
    }

    private void Restore(Material source)
    {
        var binding = _bindings[source];
        _bindings.Remove(source);
        binding.Dispose();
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
        _emptyUsers.Clear();
        _standards.Clear();
        _changed.Clear();
        _retirements.Clear();
        _pending.Clear();
        if (GodotObject.IsInstanceValid(_default)) _default.Dispose();
        _default = null;
    }
}
