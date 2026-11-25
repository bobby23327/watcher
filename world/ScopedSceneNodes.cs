using Godot;
using System;
using System.Collections.Generic;

internal sealed class ScopedSceneNodes : IDisposable
{
    private readonly Node _root;
    private readonly SceneTree _tree;
    private readonly Predicate<Node> _accept;
    private readonly Action<Node> _register;
    private readonly Action<Node> _remove;
    private readonly HashSet<Node> _pending = new();
    private bool _disposed;

    internal ScopedSceneNodes(Node root, Predicate<Node> accept, Action<Node> register, Action<Node> remove)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (!root.IsInsideTree()) throw new InvalidOperationException("The scene scope must be inside the tree.");
        (_root, _tree, _accept, _register, _remove) = (root, root.GetTree(), accept, register, remove);
        Scan(root);
        foreach (var node in root.FindChildren("*", "", true, false)) Scan(node);
        _tree.NodeAdded += Added;
        _tree.NodeRemoved += Removed;
    }

    private void Scan(Node node)
    {
        if (!_accept(node) || !Contains(_root, node)) return;
        if (node.IsNodeReady()) _register(node);
        else _pending.Add(node);
    }

    private void Added(Node node)
    {
        // NodeAdded precedes procedural mesh and material initialization in _Ready.
        if (_accept(node) && Contains(_root, node)) _pending.Add(node);
    }

    private void Removed(Node node)
    {
        _pending.Remove(node);
        if (_accept(node)) _remove(node);
    }

    internal static bool Contains(Node root, Node node)
    {
        for (var current = node; current != null; current = current.GetParent())
        {
            if (current == root) return true;
            if (current is WatchStation) return false;
        }
        return false;
    }

    internal void Flush()
    {
        if (_pending.Count == 0) return;
        var batch = new List<Node>(_pending);
        _pending.Clear();
        foreach (var node in batch)
            if (GodotObject.IsInstanceValid(node) && node.IsInsideTree())
                Scan(node);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _tree.NodeAdded -= Added;
        _tree.NodeRemoved -= Removed;
        _pending.Clear();
        _disposed = true;
    }
}
