using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

internal enum DebugSceneFrame { Station, Chart }

internal readonly record struct DebugLocationSource(string Path, DebugSceneFrame Frame, Vector3 ChartCenter,
    IReadOnlyDictionary<string, Transform3D> Mounts = null);
internal readonly record struct IndexedDebugLocation(string Id, string Title, Transform3D View, DebugSceneFrame Frame);

internal sealed class DebugSceneLocationIndex
{
    private const string MarkerScript = "res://game/debug/DebugLocationMarker.cs";
    private static readonly Regex Placeholder = new(
        """(?m)^\[node [^\r\n]*?\binstance_placeholder=("(?:[^"\\]|\\.)*")""", RegexOptions.CultureInvariant);
    private readonly Dictionary<string, bool> _containsMarker = new(StringComparer.Ordinal);

    internal IReadOnlyList<IndexedDebugLocation> Read(IEnumerable<DebugLocationSource> sources)
    {
        var locations = new List<IndexedDebugLocation>();
        foreach (var source in sources)
        {
            if (!HasMarkerDependency(source.Path)) continue;
            var nodes = new Dictionary<string, SceneNode>(StringComparer.Ordinal);
            ReadScene(LoadState(source.Path), "", nodes);
            foreach (var (path, node) in nodes)
            {
                if (!node.IsMarker) continue;
                var view = ResolveView(path, nodes, source);
                locations.Add(new(node.LocationId, node.Title, view, source.Frame));
            }
        }
        return locations;
    }

    private bool HasMarkerDependency(string path)
    {
        if (!_containsMarker.TryAdd(path, false)) return _containsMarker[path];
        foreach (string dependency in ResourceLoader.GetDependencies(path))
        {
            var resource = DependencyPath(dependency);
            if (resource != MarkerScript && (!IsScenePath(resource) || !HasMarkerDependency(resource))) continue;
            return _containsMarker[path] = true;
        }
        // Godot omits deferred scene instances from GetDependencies.
        // Text scenes expose those references without loading the scene or its assets.
        if (!path.EndsWith(".tscn", StringComparison.Ordinal) || !Godot.FileAccess.FileExists(path))
            return _containsMarker[path] = true;
        using var scene = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read)
            ?? throw new IOException($"Cannot read '{path}': {Godot.FileAccess.GetOpenError()}.");
        foreach (Match match in Placeholder.Matches(scene.GetAsText()))
            if (HasMarkerDependency(GD.StrToVar(match.Groups[1].Value).AsString()))
                return _containsMarker[path] = true;
        return false;
    }

    private static string DependencyPath(string dependency)
    {
        int separator = dependency.IndexOf("::", StringComparison.Ordinal);
        if (separator < 0) return dependency;
        if (dependency.StartsWith("uid://", StringComparison.Ordinal))
        {
            long id = ResourceUid.TextToId(dependency[..separator]);
            if (ResourceUid.HasId(id)) return ResourceUid.GetIdPath(id);
        }
        return dependency[(dependency.LastIndexOf("::", StringComparison.Ordinal) + 2)..];
    }

    private static bool IsScenePath(string path) =>
        path.EndsWith(".tscn", StringComparison.Ordinal) || path.EndsWith(".scn", StringComparison.Ordinal);

    private static SceneState LoadState(string path) => ResourceLoader.Load<PackedScene>(path)?.GetState()
        ?? throw new InvalidDataException($"Cannot read scene locations in '{path}'.");

    private void ReadScene(SceneState state, string mount, Dictionary<string, SceneNode> nodes)
    {
        var inherited = state.GetBaseSceneState();
        if (inherited != null) ReadScene(inherited, mount, nodes);
        for (int i = 0; i < state.GetNodeCount(); i++)
        {
            using var nodePath = state.GetNodePath(i);
            string path = MountedPath(mount, nodePath.ToString());
            var instance = InstanceState(state, i, inherited);
            if (instance != null) ReadScene(instance, path, nodes);
            if (!nodes.TryGetValue(path, out var node))
                nodes.Add(path, node = new());
            using var type = state.GetNodeType(i);
            if (instance == null && !type.IsEmpty) node.Type = type.ToString();
            ReadProperties(state, i, node);
        }
    }

    private SceneState InstanceState(SceneState state, int index, SceneState inherited)
    {
        if (index == 0 && inherited != null) return null;
        if (state.IsNodeInstancePlaceholder(index))
        {
            string path = state.GetNodeInstancePlaceholder(index);
            return HasMarkerDependency(path) ? LoadState(path) : null;
        }
        return state.GetNodeInstance(index)?.GetState();
    }

    private static string MountedPath(string mount, string path)
    {
        if (path == "." || path.Length == 0) return mount;
        if (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
        return mount.Length == 0 ? path : mount + "/" + path;
    }

    private static void ReadProperties(SceneState state, int index, SceneNode node)
    {
        for (int i = 0; i < state.GetNodePropertyCount(index); i++)
        {
            using var name = state.GetNodePropertyName(index, i);
            switch (name.ToString())
            {
                case "script":
                    node.IsMarker = state.GetNodePropertyValue(index, i).AsGodotObject() is Script { ResourcePath: MarkerScript };
                    break;
                case nameof(DebugLocationMarker.LocationId): node.LocationId = state.GetNodePropertyValue(index, i).AsString(); break;
                case nameof(DebugLocationMarker.Title): node.Title = state.GetNodePropertyValue(index, i).AsString(); break;
                case "transform": node.Local = state.GetNodePropertyValue(index, i).AsTransform3D(); break;
                case "position": node.Local.Origin = state.GetNodePropertyValue(index, i).AsVector3(); break;
                case "rotation_order": node.RotationOrder = (EulerOrder)state.GetNodePropertyValue(index, i).AsInt32(); break;
                case "rotation": node.SetRotation(Basis.FromEuler(state.GetNodePropertyValue(index, i).AsVector3(), node.RotationOrder)); break;
                case "quaternion": node.SetRotation(new Basis(state.GetNodePropertyValue(index, i).AsQuaternion())); break;
                case "scale": node.Local.Basis = node.Local.Basis.Orthonormalized().ScaledLocal(state.GetNodePropertyValue(index, i).AsVector3()); break;
                case "top_level": node.TopLevel = state.GetNodePropertyValue(index, i).AsBool(); break;
            }
        }
    }

    private static Transform3D ResolveView(string path, Dictionary<string, SceneNode> nodes, DebugLocationSource source)
    {
        if (path.Length == 0)
            return source.Frame == DebugSceneFrame.Station ? Transform3D.Identity : new(nodes[path].Local.Basis, source.ChartCenter);
        var node = nodes[path];
        if (node.TopLevel || !ClassDB.IsParentClass(node.Type, "Node3D"))
            throw new InvalidDataException($"Debug location in '{source.Path}' has a detached 3D transform at '{path}'.");
        var local = source.Mounts?.GetValueOrDefault(path, node.Local) ?? node.Local;
        int separator = path.LastIndexOf('/');
        string parent = separator < 0 ? "" : path[..separator];
        return ResolveView(parent, nodes, source) * local;
    }

    private sealed class SceneNode
    {
        internal bool IsMarker;
        internal string Type = "";
        internal string LocationId = "";
        internal string Title = "";
        internal Transform3D Local = Transform3D.Identity;
        internal EulerOrder RotationOrder = EulerOrder.Yxz;
        internal bool TopLevel;

        internal void SetRotation(Basis rotation) => Local.Basis = rotation.ScaledLocal(Local.Basis.Scale);
    }
}
