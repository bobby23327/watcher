using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

internal enum RegionalStreamLane
{
    StationRegion,
    StationDetail,
    VoyageCoast,
    VoyageObstacle
}

internal sealed class RegionalStreamFrameBudget
{
    private const ulong StartupSeconds = 15;
    private const ulong MillisecondsPerSecond = 1000;
    private const ulong StartupSceneryIntervalFrames = 3;
    private readonly record struct Request(ulong Owner, RegionalStreamLane Lane);
    private readonly record struct Waiting(Request Request, ulong LastFrame);
    private readonly record struct Retirement(Node Owner, RegionalStreamLane Lane, VoyageSceneRetirement Work);

    private static readonly ConditionalWeakTable<SceneTree, RegionalStreamFrameBudget> Budgets = new();
    private readonly List<Waiting> _waiting = [];
    private readonly Queue<Retirement> _retirements = new();
    private SceneTree _retirementTree;
    private ulong _frame = ulong.MaxValue;
    private bool _claimed;
    private ulong _handoffOwner;
    private ulong _startupUntil;
    private ulong _nextSceneryFrame;

    internal static void BeginControlHandoff(Node owner)
    {
        var budget = For(owner);
        ulong instance = owner.GetInstanceId();
        if (budget._handoffOwner == instance) return;
        budget._handoffOwner = instance;
        budget._startupUntil = Time.GetTicksMsec() + StartupSeconds * MillisecondsPerSecond;
        budget._nextSceneryFrame = Engine.GetProcessFrames() + StartupSceneryIntervalFrames;
    }

    internal static bool TryClaim(Node owner, RegionalStreamLane lane) =>
        For(owner).Claim(new(owner.GetInstanceId(), lane), Engine.GetProcessFrames());

    internal static bool TryClaimScenery(Node owner, RegionalStreamLane lane)
    {
        var budget = For(owner);
        ulong frame = Engine.GetProcessFrames();
        bool startup = Time.GetTicksMsec() < budget._startupUntil;
        if (startup && frame < budget._nextSceneryFrame) return false;
        if (!budget.Claim(new(owner.GetInstanceId(), lane), frame)) return false;
        if (startup) budget._nextSceneryFrame = frame + StartupSceneryIntervalFrames;
        return true;
    }

    private static RegionalStreamFrameBudget For(Node owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!owner.IsInsideTree())
            throw new InvalidOperationException("Regional streaming requires an active scene tree.");
        return Budgets.GetValue(owner.GetTree(), static _ => new());
    }

    internal static void Retire(SceneTree tree, Node owner, RegionalStreamLane lane, Node root)
    {
        var budget = Budgets.GetValue(tree, static _ => new());
        budget.EnqueueRetirement(tree, new(owner, lane, new(root)));
    }

    private void EnqueueRetirement(SceneTree tree, Retirement retirement)
    {
        _retirements.Enqueue(retirement);
        if (_retirementTree != null) return;
        _retirementTree = tree;
        tree.ProcessFrame += AdvanceRetirement;
        tree.Root.TreeExiting += CloseRetirements;
    }

    private void AdvanceRetirement()
    {
        var next = _retirements.Peek();
        var active = GodotObject.IsInstanceValid(next.Owner) && next.Owner.IsInsideTree() ? next.Owner : _retirementTree.Root;
        if (!TryClaim(active, next.Lane) || !next.Work.Advance()) return;
        _retirements.Dequeue();
        if (_retirements.Count == 0) StopRetirements();
    }

    private void CloseRetirements()
    {
        StopRetirements();
        while (_retirements.TryDequeue(out var retired)) retired.Work.FreeRemaining();
    }

    private void StopRetirements()
    {
        _retirementTree.ProcessFrame -= AdvanceRetirement;
        _retirementTree.Root.TreeExiting -= CloseRetirements;
        _retirementTree = null;
    }

    private bool Claim(Request request, ulong frame)
    {
        if (_frame != frame) BeginFrame(frame);
        int index = _waiting.FindIndex(entry => entry.Request == request);
        if (!_claimed && (_waiting.Count == 0 || index == 0))
        {
            if (index == 0) _waiting.RemoveAt(0);
            _claimed = true;
            return true;
        }
        if (index < 0) _waiting.Add(new(request, frame));
        else _waiting[index] = new(request, frame);
        return false;
    }

    private void BeginFrame(ulong frame)
    {
        if (frame > 0) _waiting.RemoveAll(entry => entry.LastFrame < frame - 1);
        _frame = frame;
        _claimed = false;
    }
}
