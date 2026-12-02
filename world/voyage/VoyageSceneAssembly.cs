using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal interface IVoyageBatchedScene
{
    VoyageSceneAssembly BeginAssembly();
}

internal sealed class VoyageSceneAssembly
{
    private readonly Branch[] _branches;
    private readonly VoyageBakedSections[] _sections;
    private readonly Action _complete;
    private int _attached;
    private int _sectionGroup;

    public VoyageSceneAssembly(Node3D scene, NodePath[] paths, Action complete, NodePath[] sections = null)
    {
        if (scene.IsInsideTree() || paths.Length == 0)
            throw new InvalidOperationException("A voyage assembly needs detached scene branches.");
        _complete = complete;
        _branches = ResolveBranches(scene, paths);
        _sections = ResolveSections(scene, sections ?? []);
        foreach (var section in _sections) section.Prepare();
        foreach (var branch in _branches) branch.Detach();
    }

    public bool AttachNext()
    {
        if (_attached < _branches.Length)
        {
            _branches[_attached++].Attach();
            return _attached == _branches.Length && _sections.Length == 0 && _complete == null;
        }
        if (_sectionGroup < _sections.Length)
        {
            if (_sections[_sectionGroup].AttachNext()) _sectionGroup++;
            return _sectionGroup == _sections.Length && _complete == null;
        }
        _complete?.Invoke();
        return true;
    }

    public void FreeUnattached()
    {
        for (; _attached < _branches.Length; _attached++) _branches[_attached].Root.Free();
    }

    private static Branch[] ResolveBranches(Node3D scene, NodePath[] paths)
    {
        var branches = new Branch[paths.Length];
        for (int i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            var branch = scene.GetNodeOrNull(path);
            if (branch == null || !scene.IsAncestorOf(branch))
                throw new InvalidDataException($"Invalid voyage assembly branch {path} in {scene.SceneFilePath}.");
            for (int j = 0; j < i; j++)
            {
                var previous = branches[j].Root;
                if (previous == branch || previous.IsAncestorOf(branch) || branch.IsAncestorOf(previous))
                    throw new InvalidDataException($"Voyage assembly branch {path} overlaps {paths[j]}.");
            }
            branches[i] = new Branch(branch);
        }
        return branches;
    }

    private static VoyageBakedSections[] ResolveSections(Node3D scene, NodePath[] paths)
    {
        var groups = new VoyageBakedSections[paths.Length];
        for (int i = 0; i < paths.Length; i++)
            groups[i] = scene.GetNodeOrNull<VoyageBakedSections>(paths[i])
                ?? throw new InvalidDataException($"Invalid baked voyage sections {paths[i]} in {scene.SceneFilePath}.");
        return groups;
    }

    private sealed class Branch(Node root)
    {
        private readonly Node _parent = root.GetParent();
        private readonly int _index = root.GetIndex();
        private readonly List<(Node Node, Node Owner)> _owners = [];
        public Node Root { get; } = root;

        public void Detach()
        {
            SuspendOwners(Root);
            _parent.RemoveChild(Root);
        }

        public void Attach()
        {
            _parent.AddChild(Root);
            _parent.MoveChild(Root, Math.Min(_index, _parent.GetChildCount() - 1));
            foreach (var (node, owner) in _owners) node.Owner = owner;
            _owners.Clear();
        }

        private void SuspendOwners(Node node)
        {
            var owner = node.Owner;
            if (owner != null && owner != Root && !Root.IsAncestorOf(owner))
            {
                _owners.Add((node, owner));
                node.Owner = null;
            }
            for (int i = 0; i < node.GetChildCount(); i++) SuspendOwners(node.GetChild(i));
        }
    }
}
