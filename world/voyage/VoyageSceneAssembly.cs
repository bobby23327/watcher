using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

internal interface IVoyageBatchedScene
{
    VoyageSceneAssembly BeginAssembly();
}

internal sealed class VoyageSceneAssembly
{
    private const double TraceMountThresholdMillis = 5;
    private static readonly bool TraceMount = Array.IndexOf(OS.GetCmdlineUserArgs(), "trace-coast-install") >= 0;
    private readonly Branch[] _branches;
    private readonly VoyageBakedSections[] _sections;
    private readonly Action _complete;
    private readonly Func<Node, bool> _splitRetiringBranch;
    private IEnumerator<Action> _branchSteps;
    private IEnumerator<Action> _completion;
    private int _attached;
    private int _sectionGroup;
    private int _retiredSectionGroup;
    private int _nextRetiringBranch;
    private VoyageSceneRetirement _retiringBranch;

    public VoyageSceneAssembly(Node3D scene, NodePath[] paths, Action complete, NodePath[] sections = null,
        Func<Node, IEnumerable<Action>> prepareBranch = null, Func<Node, bool> splitRetiringBranch = null,
        Func<Node, bool> splitMountingBranch = null, IEnumerable<Action> completionSteps = null)
    {
        if (scene.IsInsideTree() || paths.Length == 0)
            throw new InvalidOperationException("A voyage assembly needs detached scene branches.");
        if (complete != null && completionSteps != null)
            throw new ArgumentException("Specify one form of voyage assembly completion.", nameof(completionSteps));
        _splitRetiringBranch = splitRetiringBranch;
        _branches = ResolveBranches(scene, paths, prepareBranch, splitMountingBranch);
        _sections = ResolveSections(scene, sections ?? []);
        _complete = complete;
        _completion = completionSteps?.GetEnumerator();
        foreach (var section in _sections) section.Prepare();
        for (int i = _branches.Length - 1; i >= 0; i--) _branches[i].Detach();
    }

    public bool AttachNext()
    {
        if (Advance(ref _branchSteps)) return false;
        if (_attached < _branches.Length)
        {
            var branch = _branches[_attached];
            _branchSteps = branch.Steps?.GetEnumerator();
            branch.Attach(PublishedIndex(branch));
            return ++_attached == _branches.Length && _branchSteps == null && _sections.Length == 0 && !HasCompletion;
        }
        if (_sectionGroup < _sections.Length)
        {
            if (_sections[_sectionGroup].AttachNext()) _sectionGroup++;
            return _sectionGroup == _sections.Length && !HasCompletion;
        }
        _complete?.Invoke();
        return !Advance(ref _completion);
    }

    private bool HasCompletion => _complete != null || _completion != null;

    private int PublishedIndex(Branch branch)
    {
        int index = branch.Index;
        for (int i = _attached + 1; i < _branches.Length; i++)
            if (_branches[i].Parent == branch.Parent && _branches[i].Index < branch.Index) index--;
        return index;
    }

    public void FreeUnattached()
    {
        StopPreparation();
        for (; _attached < _branches.Length; _attached++)
            if (GodotObject.IsInstanceValid(_branches[_attached].Root)) _branches[_attached].Root.Free();
    }

    internal void BeginRetirement()
    {
        StopPreparation();
        _nextRetiringBranch = _branches.Length;
    }

    private void StopPreparation()
    {
        _branchSteps?.Dispose();
        _branchSteps = null;
        _completion?.Dispose();
        _completion = null;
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

    private static bool Advance(ref IEnumerator<Action> steps)
    {
        if (steps == null) return false;
        if (steps.MoveNext())
        {
            steps.Current();
            return true;
        }
        steps.Dispose();
        steps = null;
        return false;
    }

    private static Branch[] ResolveBranches(Node3D scene, NodePath[] paths, Func<Node, IEnumerable<Action>> prepare,
        Func<Node, bool> split)
    {
        var roots = new Node[paths.Length];
        for (int i = 0; i < paths.Length; i++)
        {
            var path = paths[i];
            var branch = scene.GetNodeOrNull(path);
            if (branch == null || !scene.IsAncestorOf(branch))
                throw new InvalidDataException($"Invalid voyage assembly branch {path} in {scene.SceneFilePath}.");
            for (int j = 0; j < i; j++)
            {
                var previous = roots[j];
                if (previous == branch || previous.IsAncestorOf(branch) || branch.IsAncestorOf(previous))
                    throw new InvalidDataException($"Voyage assembly branch {path} overlaps {paths[j]}.");
            }
            roots[i] = branch;
        }
        var branches = new List<Branch>();
        foreach (var root in roots) CollectMountingBranches(root, branches, prepare, split);
        return [.. branches];
    }

    private static void CollectMountingBranches(Node root, List<Branch> branches,
        Func<Node, IEnumerable<Action>> prepare, Func<Node, bool> split)
    {
        var steps = prepare?.Invoke(root);
        branches.Add(new(root, steps));
        if (steps != null || split?.Invoke(root) != true) return;
        for (int i = 0; i < root.GetChildCount(); i++) CollectMountingBranches(root.GetChild(i), branches, prepare, split);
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
        private readonly List<(Node Node, Node Owner)> _owners = [];
        public Node Root { get; } = root;
        public Node Parent { get; } = root.GetParent();
        public int Index { get; } = root.GetIndex();
        public IEnumerable<Action> Steps { get; } = steps;

        public void Detach()
        {
            SuspendOwners(Root);
            Parent.RemoveChild(Root);
        }

        public void Attach(int index)
        {
            long started = TraceMount ? Stopwatch.GetTimestamp() : 0;
            Parent.AddChild(Root);
            Parent.MoveChild(Root, index);
            foreach (var (node, owner) in _owners) node.Owner = owner;
            _owners.Clear();
            if (TraceMount) TraceAttachment(started);
        }

        private void TraceAttachment(long started)
        {
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (elapsed >= TraceMountThresholdMillis)
                GD.Print(FormattableString.Invariant($"Voyage branch {Root.GetPath()} ms={elapsed:F2}"));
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
