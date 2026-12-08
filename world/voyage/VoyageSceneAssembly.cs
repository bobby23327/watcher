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
    private readonly Func<Node, bool> _splitRetiringBranch;
    private IEnumerator<Action> _branchSteps;
    private int _attached;
    private int _sectionGroup;
    private int _retiredSectionGroup;
    private int _nextRetiringBranch;
    private VoyageSceneRetirement _retiringBranch;

    public VoyageSceneAssembly(Node3D scene, NodePath[] paths, Action complete, NodePath[] sections = null,
        Func<Node, IEnumerable<Action>> prepareBranch = null, Func<Node, bool> splitRetiringBranch = null)
    {
        if (scene.IsInsideTree() || paths.Length == 0)
            throw new InvalidOperationException("A voyage assembly needs detached scene branches.");
        _complete = complete;
        _splitRetiringBranch = splitRetiringBranch;
        _branches = ResolveBranches(scene, paths, prepareBranch);
        _sections = ResolveSections(scene, sections ?? []);
        foreach (var section in _sections) section.Prepare();
        foreach (var branch in _branches) branch.Detach();
    }

    public bool AttachNext()
    {
        if (AdvanceBranch()) return false;
        if (_attached < _branches.Length)
        {
            var branch = _branches[_attached];
            _branchSteps = branch.Steps?.GetEnumerator();
            branch.Attach();
            _attached++;
            return _branchSteps == null && _attached == _branches.Length && _sections.Length == 0 && _complete == null;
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
        StopBranchPreparation();
        for (; _attached < _branches.Length; _attached++)
            if (GodotObject.IsInstanceValid(_branches[_attached].Root)) _branches[_attached].Root.Free();
    }

    internal void BeginRetirement()
    {
        StopBranchPreparation();
        _nextRetiringBranch = _branches.Length;
    }

    private void StopBranchPreparation()
    {
        _branchSteps?.Dispose();
        _branchSteps = null;
    }

    internal bool RetireNext()
    {
        if (_retiredSectionGroup < _sections.Length)
        {
            if (_sections[_retiredSectionGroup].RetireNext()) _retiredSectionGroup++;
            return false;
        }
        if (_nextRetiringBranch == 0) return true;
        if (_retiringBranch == null)
        {
            var root = _branches[_nextRetiringBranch - 1].Root;
            _retiringBranch = new(root, _splitRetiringBranch?.Invoke(root) == true);
        }
        if (_retiringBranch.Advance())
        {
            _retiringBranch = null;
            _nextRetiringBranch--;
        }
        return false;
    }

    private bool AdvanceBranch()
    {
        if (_branchSteps == null) return false;
        if (_branchSteps.MoveNext())
        {
            _branchSteps.Current();
            return true;
        }
        _branchSteps.Dispose();
        _branchSteps = null;
        return false;
    }

    private static Branch[] ResolveBranches(Node3D scene, NodePath[] paths, Func<Node, IEnumerable<Action>> prepare)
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
            branches[i] = new Branch(branch, prepare?.Invoke(branch));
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

    private sealed class Branch(Node root, IEnumerable<Action> steps)
    {
        private readonly Node _parent = root.GetParent();
        private readonly int _index = root.GetIndex();
        private readonly List<(Node Node, Node Owner)> _owners = [];
        public Node Root { get; } = root;
        public IEnumerable<Action> Steps { get; } = steps;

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

internal sealed class VoyageSceneRetirement
{
    private const int UnitsPerStep = 8;
    private readonly Stack<Node> _pending = new();
    private readonly Node _root;
    private readonly bool _splitRoot;

    internal VoyageSceneRetirement(Node root, bool splitRoot = false)
    {
        _root = root;
        _splitRoot = splitRoot;
        _pending.Push(root);
    }

    internal bool Advance()
    {
        for (int unit = 0; unit < UnitsPerStep && _pending.TryPeek(out var node); unit++)
        {
            // Preserve authored lifecycle callbacks on scripted roots and their dependencies.
            int count = node.GetChildCount(includeInternal: true);
            if (count != 0 && ((_splitRoot && node == _root) || CanSplit(node)))
            {
                _pending.Push(node.GetChild(count - 1, includeInternal: true));
                continue;
            }
            _pending.Pop().Free();
        }
        return _pending.Count == 0;
    }

    internal void FreeRemaining()
    {
        if (GodotObject.IsInstanceValid(_root)) _root.Free();
        _pending.Clear();
    }

    private static bool CanSplit(Node node) => node.GetScript().AsGodotObject() == null &&
        (node is GeometryInstance3D || node.GetType() == typeof(Node3D) || node.GetType() == typeof(Node) ||
        node.GetType() == typeof(StaticBody3D));
}
