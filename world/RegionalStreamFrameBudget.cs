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
    private readonly record struct Request(ulong Owner, RegionalStreamLane Lane);
    private readonly record struct Waiting(Request Request, ulong LastFrame);

    private static readonly ConditionalWeakTable<SceneTree, RegionalStreamFrameBudget> Budgets = new();
    private readonly List<Waiting> _waiting = [];
    private ulong _frame = ulong.MaxValue;
    private bool _claimed;

    internal static bool TryClaim(Node owner, RegionalStreamLane lane)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!owner.IsInsideTree())
            throw new InvalidOperationException("Regional streaming requires an active scene tree.");
        var budget = Budgets.GetValue(owner.GetTree(), static _ => new());
        return budget.Claim(new(owner.GetInstanceId(), lane), Engine.GetProcessFrames());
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
