using Godot;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const float StrandedReach = 1.9f;
    private const float StrandedMinFacing = 0.75f;
    private StrandedFlotsamViews _strandedFlotsam;

    private void StepStrandedFlotsam(double now)
    {
        if (!_playerActive || !_flotsam.Drift.HasIndexedItems)
        {
            _strandedFlotsam?.Clear();
            return;
        }
        _strandedFlotsam ??= new(this, Sea);
        _strandedFlotsam.Step(_flotsam.Drift, now, ToChart(_player.GlobalPosition), _frame.Origin);
    }

    private PatrolInteractionChoice StrandedFlotsamChoice()
    {
        if (_strandedFlotsam == null) return default;
        PatrolInteractionChoice best = default;
        float tide = Sea.GlobalPosition.Y + Sea.TideLevel;
        foreach (var view in _strandedFlotsam.Views)
        {
            if (view.Node is not { Visible: true } node) continue;
            Vector3 at = node.GlobalPosition;
            if (at.Y < tide || !Near(at, StrandedReach)) continue;
            var choice = AimAt(Kind.TakeStrandedFlotsam, node, at, view.FocusId);
            if (choice.Facing >= StrandedMinFacing && choice.Outranks(best)) best = choice;
        }
        return best.Offered && ClearHookRay(_player.Lens.GlobalPosition, best.Target.GlobalPosition) ? best : default;
    }

    private void TakeStrandedFlotsam(Node3D target)
    {
        if (target == null || !ReferenceEquals(StrandedFlotsamChoice().Target, target)) return;
        foreach (var view in _strandedFlotsam.Views)
        {
            if (!ReferenceEquals(view.Node, target)) continue;
            if (RecoverRepairMaterial(view.Id, FlotsamKind.Driftwood)) _strandedFlotsam.Hide(view);
            return;
        }
    }
}
