using Godot;
using System;

[Tool]
public partial class StationDetailModel : Node3D
{
    internal const string ModelName = "Model";

    [Export(PropertyHint.File, "*.glb,*.gltf,*.tscn")]
    public string ModelPath { get; set; }

    internal bool IsLoaded => HasNode(ModelName);

    public override void _Ready()
    {
        if (IsLoaded) return;
        if (string.IsNullOrWhiteSpace(ModelPath) || !ResourceLoader.Exists(ModelPath, "PackedScene"))
            throw new InvalidOperationException($"{GetPath()} needs a valid detail scene: {ModelPath}.");
        for (Node parent = GetParent(); parent != null; parent = parent.GetParent())
        {
            if (parent is not WatchStation station) continue;
            if (station.EnqueueDetail(this)) return;
            break;
        }
        LoadImmediately();
    }

    internal void LoadImmediately()
    {
        if (IsLoaded) return;
        var scene = ResourceLoader.Load<PackedScene>(ModelPath)
            ?? throw new InvalidOperationException($"Cannot load station detail {ModelPath}.");
        Attach(InstantiateModel(scene));
    }

    internal Node3D InstantiateModel(PackedScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var instance = scene.Instantiate<Node3D>();
        instance.Name = ModelName;
        return instance;
    }

    internal void Attach(Node3D instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (IsLoaded) throw new InvalidOperationException($"Station detail is already loaded at {GetPath()}.");
        AddChild(instance);
    }
}
