using Godot;
using System;
using System.IO;

internal sealed class VoyageStructureVisualAssembly
{
    private static readonly StringName RootType = new(nameof(Node3D));
    private static readonly StringName SectorType = new(nameof(MeshInstance3D));
    private static readonly NodePath RootPath = new(".");
    private readonly Sector[] _sectors;
    private int _attached;
    internal Node3D Root { get; }

    private readonly record struct Sector(StringName Name, ArrayMesh Mesh);

    internal VoyageStructureVisualAssembly(PackedScene baked)
    {
        ArgumentNullException.ThrowIfNull(baked);
        var source = baked.GetState();
        string path = baked.ResourcePath;
        _sectors = ReadSectors(source, path);
        Root = new Node3D { Name = source.GetNodeName(0), SceneFilePath = path, Visible = false };
    }

    internal bool AttachNext()
    {
        // Assigning Mesh creates a render instance even before the node enters a world.
        var sector = _sectors[_attached++];
        var instance = new MeshInstance3D { Name = sector.Name, Mesh = sector.Mesh };
        Root.AddChild(instance);
        instance.Owner = Root;
        return _attached == _sectors.Length;
    }

    private static Sector[] ReadSectors(SceneState source, string path)
    {
        int count = source.GetNodeCount();
        if (count < 2 || source.GetNodeType(0) != RootType || HasSceneOverrides(source, 0) ||
            source.GetNodePropertyCount(0) != 0 || source.GetConnectionCount() != 0)
            throw new InvalidDataException($"Megastructure {path} must contain a plain root and baked visual sectors.");
        var sectors = new Sector[count - 1];
        for (int index = 1; index < count; index++) sectors[index - 1] = ReadSector(source, path, index);
        return sectors;
    }

    private static Sector ReadSector(SceneState source, string path, int index)
    {
        var name = source.GetNodeName(index);
        using var parent = source.GetNodePath(index, forParent: true);
        using var owner = source.GetNodeOwnerPath(index);
        if (source.GetNodeType(index) != SectorType || parent != RootPath || owner != RootPath ||
            HasSceneOverrides(source, index) || source.GetNodePropertyCount(index) != 1 ||
            source.GetNodePropertyName(index, 0) != MeshInstance3D.PropertyName.Mesh ||
            source.GetNodePropertyValue(index, 0).AsGodotObject() is not ArrayMesh { ResourceLocalToScene: false } mesh)
            throw new InvalidDataException($"Megastructure {path}/{name} must be a plain baked mesh sector.");
        return new Sector(name, mesh);
    }

    private static bool HasSceneOverrides(SceneState source, int index) =>
        source.GetNodeInstance(index) != null || source.IsNodeInstancePlaceholder(index) || source.GetNodeGroups(index).Length != 0;
}
