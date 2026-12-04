using Godot;
using System;
using System.Collections.Generic;
using System.IO;

[Tool]
public partial class VoyageBakedSections : Node3D
{
    private static readonly NodePath RootPath = new(".");
    private static readonly StringName RootType = new(nameof(Node3D));
    private static readonly StringName SectionType = new(nameof(MeshInstance3D));
    private readonly Dictionary<Material, Material> _localMaterials = new();
    private Section[] _pending;
    private int _next;

    [Export] public PackedScene Source { get; set; }

    public override void _Ready() => Populate();

    internal void Populate()
    {
        if (_pending != null) return;
        Prepare();
        while (!AttachNext()) { }
    }

    internal void Prepare()
    {
        if (_pending != null) throw new InvalidOperationException($"Baked sections on {Name} are already prepared.");
        if (Source == null) throw new InvalidDataException($"{Name} needs a baked section scene.");
        var state = Source.GetState();
        int count = state.GetNodeCount();
        if (count < 2 || !IsPlainNode(state, 0, RootType) || state.GetNodePropertyCount(0) != 0 || state.GetConnectionCount() != 0)
            throw new InvalidDataException($"{Source.ResourcePath} must have a plain root with baked mesh sections.");
        var sections = new Section[count - 1];
        for (int index = 1; index < count; index++) sections[index - 1] = ReadSection(state, index);
        _pending = sections;
    }

    internal bool AttachNext()
    {
        var section = _pending[_next++];
        var mesh = new MeshInstance3D { Name = section.Name };
        foreach (var (name, value) in section.Properties) mesh.Set(name, value);
        // Assigning either resource can start renderer work even while the coast is hidden.
        mesh.MaterialOverride = LocalMaterial(section.Material);
        mesh.Mesh = section.Mesh;
        AddChild(mesh);
        if (!Engine.IsEditorHint()) mesh.Owner = this;
        if (_next < _pending.Length) return false;
        _pending = [];
        _localMaterials.Clear();
        return true;
    }

    internal bool RetireNext()
    {
        if (_next == 0) return true;
        // Baked sections are appended after the authored children such as the occluder.
        GetChild<MeshInstance3D>(GetChildCount() - 1).Free();
        return --_next == 0;
    }

    private Material LocalMaterial(Material source)
    {
        if (!source.ResourceLocalToScene) return source;
        if (_localMaterials.TryGetValue(source, out var local)) return local;
        local = (Material)source.Duplicate();
        _localMaterials.Add(source, local);
        return local;
    }

    private Section ReadSection(SceneState state, int index)
    {
        string path = $"{Source.ResourcePath}/{state.GetNodeName(index)}";
        using var parent = state.GetNodePath(index, forParent: true);
        using var owner = state.GetNodeOwnerPath(index);
        if (!IsPlainNode(state, index, SectionType) || parent != RootPath || owner != RootPath)
            throw new InvalidDataException($"{path} must be a baked mesh section under the scene root.");
        return ReadProperties(state, index, path);
    }

    private static bool IsPlainNode(SceneState state, int index, StringName type) =>
        state.GetNodeType(index) == type && state.GetNodeInstance(index) == null &&
        !state.IsNodeInstancePlaceholder(index) && state.GetNodeGroups(index).Length == 0;

    private static Section ReadProperties(SceneState state, int index, string path)
    {
        ArrayMesh mesh = null;
        ShaderMaterial material = null;
        var properties = new List<(StringName Name, Variant Value)>();
        for (int property = 0; property < state.GetNodePropertyCount(index); property++)
        {
            var name = state.GetNodePropertyName(index, property);
            var value = state.GetNodePropertyValue(index, property);
            if (name == MeshInstance3D.PropertyName.Mesh) mesh = value.AsGodotObject() as ArrayMesh;
            else if (name == GeometryInstance3D.PropertyName.MaterialOverride) material = value.AsGodotObject() as ShaderMaterial;
            else if (IsDisplayProperty(name)) properties.Add((name, value));
            else throw new InvalidDataException($"Unexpected section property {name} in {path}.");
        }
        if (mesh == null || mesh.ResourceLocalToScene || material == null)
            throw new InvalidDataException($"{path} must have a shared baked mesh and a shader material.");
        return new(state.GetNodeName(index), mesh, material, [.. properties]);
    }

    private static bool IsDisplayProperty(StringName name) => name == GeometryInstance3D.PropertyName.CastShadow ||
        name == GeometryInstance3D.PropertyName.LodBias || name == GeometryInstance3D.PropertyName.VisibilityRangeEnd ||
        name == GeometryInstance3D.PropertyName.VisibilityRangeEndMargin;

    private readonly record struct Section(StringName Name, ArrayMesh Mesh, ShaderMaterial Material,
        (StringName Name, Variant Value)[] Properties);
}
