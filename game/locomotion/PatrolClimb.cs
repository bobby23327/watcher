using Godot;
using System;

internal sealed class PatrolClimb
{
    private enum Phase { Free, AlignToRail, Climb, StepOntoLanding }
    private enum Travel { Moving, Reached, Blocked }
    private const float PositionTolerance = 0.003f;
    private const float SupportProbeAbove = 0.12f;
    private const float SupportProbeBelow = 0.16f;
    private const float RungSpeedVariation = 0.16f;
    private readonly PatrolPlayer _owner;
    private readonly Godot.Collections.Array<Rid> _exclude = new();
    private Phase _phase;
    private PatrolLadder _ladder;
    private PatrolLadder.End _end;
    private Transform3D _landing;
    private Transform3D? _leftLedge, _rightLedge;
    private bool _searchedLedge;

    internal PatrolClimb(PatrolPlayer owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _owner = owner;
        _exclude.Add(owner.GetRid());
    }

    internal bool Active => _phase != Phase.Free;
    internal float RungPhase { get; private set; }

    internal float InterpolatedRungPhase => TrySample(out var sample)
        ? sample.Rider.Origin.Y * Mathf.Pi / _ladder.RungSpacing : RungPhase;

    internal float FacingOffset
    {
        get
        {
            if (!TrySample(out var sample)) return 0;
            var back = sample.Rider.Basis.Orthonormalized().Transposed() * Vector3.Back;
            return Mathf.Atan2(back.X, back.Z);
        }
    }

    internal bool TryRung(KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        return TrySample(out var sample) && _ladder.TryGripRung(hand, sample, out contact);
    }

    internal bool TryFoot(KeeperHand hand, out KeeperFootPose foot)
    {
        foot = default;
        return TrySample(out var sample) && _ladder.TryBootRung(hand, sample, hand == KeeperHand.Left ? _leftLedge : _rightLedge, out foot);
    }

    private bool TrySample(out PatrolLadder.VisualSample sample)
    {
        sample = default;
        if (!GodotObject.IsInstanceValid(_ladder) || !_ladder.IsInsideTree() || _ladder.IsQueuedForDeletion())
            return false;
        bool transferring = _phase is Phase.AlignToRail or Phase.StepOntoLanding;
        sample = _ladder.Sample(_owner.GetGlobalTransformInterpolated(), transferring, _end, _landing);
        return true;
    }

    private Transform3D AtLanding(Vector3 feet) =>
        _ladder.GlobalTransform.AffineInverse() * new Transform3D(_owner.GlobalBasis.Orthonormalized(), feet);

    internal void Reset()
    {
        _phase = Phase.Free;
        _ladder = null;
        _leftLedge = _rightLedge = null;
        _searchedLedge = false;
    }

    internal bool Advance(float forward, bool confirm, float delta)
    {
        if (!float.IsFinite(forward) || Mathf.Abs(forward) > 1f)
            throw new ArgumentOutOfRangeException(nameof(forward));
        if (!float.IsFinite(delta) || delta <= 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        if (Active && !HasLiveLadder()) Reset();
        if (!Active && (!confirm || !TryEnter())) return false;
        var ladder = _ladder;
        _owner.Velocity = Vector3.Zero;
        switch (_phase)
        {
            case Phase.AlignToRail: Align(delta); break;
            case Phase.Climb: Climb(forward, delta); break;
            case Phase.StepOntoLanding: StepOntoLanding(forward, delta); break;
        }
        float height = ladder.ToLocal(_owner.GlobalPosition).Y;
        if (Active && !_searchedLedge && height > ladder.Height - PatrolLadder.LedgeApproach) SampleLedge(ladder);
        RungPhase = height * Mathf.Pi / ladder.RungSpacing;
        return true;
    }

    private void SampleLedge(PatrolLadder ladder)
    {
        _leftLedge = ladder.LedgeBoot(_owner, KeeperHand.Left);
        _rightLedge = ladder.LedgeBoot(_owner, KeeperHand.Right);
        _searchedLedge = true;
    }

    private bool HasLiveLadder() =>
        GodotObject.IsInstanceValid(_ladder) && _ladder.IsInsideTree() && !_ladder.IsQueuedForDeletion()
        && ScopedSceneNodes.Contains(LadderScope(), _ladder);

    private Node LadderScope()
    {
        for (Node node = _owner.GetParent(); node != null; node = node.GetParent())
        {
            if (node is WatchStation) return node;
            if (node is IslandVisit visit) return visit.Station;
        }
        return _owner.GetParent();
    }

    private bool TryEnter()
    {
        if (_owner.CurrentMedium != SurveyWalker.Medium.Land || !HasSupport(_owner.GlobalPosition)) return false;
        var scope = LadderScope();
        float nearest = float.PositiveInfinity;
        foreach (var node in _owner.GetTree().GetNodesInGroup(PatrolLadder.GroupName))
        {
            if (node is not PatrolLadder ladder || ladder.IsQueuedForDeletion()) continue;
            if (!ScopedSceneNodes.Contains(scope, ladder)) continue;
            ConsiderEnd(ladder, PatrolLadder.End.Bottom, ref nearest);
            ConsiderEnd(ladder, PatrolLadder.End.Top, ref nearest);
        }
        if (_ladder == null) return false;
        _landing = AtLanding(_owner.GlobalPosition);
        _phase = Phase.AlignToRail;
        return true;
    }

    private void ConsiderEnd(PatrolLadder ladder, PatrolLadder.End end, ref float nearest)
    {
        float distance = _owner.GlobalPosition.DistanceTo(ladder.LandingFeet(end));
        if (distance > ladder.EntryReach || distance >= nearest || !ladder.FacesEntrance(_owner, end)) return;
        if (!HasSupport(ladder.LandingFeet(end)) || !PathClear(ladder.RailEnd(end))) return;
        nearest = distance;
        _ladder = ladder;
        _end = end;
    }

    private bool PathClear(Vector3 target)
    {
        var motion = target - _owner.GlobalPosition;
        return motion.LengthSquared() <= PositionTolerance * PositionTolerance
            || !_owner.TestMove(_owner.GlobalTransform, motion, null, _owner.SafeMargin);
    }

    private bool HasSupport(Vector3 feet)
    {
        using var query = PhysicsRayQueryParameters3D.Create(feet + Vector3.Up * SupportProbeAbove,
            feet + Vector3.Down * SupportProbeBelow, _owner.CollisionMask, _exclude);
        var hit = _owner.GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count > 0 && hit["normal"].AsVector3().Dot(Vector3.Up) >= Mathf.Cos(_owner.FloorMaxAngle);
    }

    private Travel TravelTo(Vector3 target, float maxDistance)
    {
        var remaining = target - _owner.GlobalPosition;
        if (remaining.Length() <= PositionTolerance) return Travel.Reached;
        var hit = _owner.MoveAndCollide(remaining.LimitLength(maxDistance), false, _owner.SafeMargin);
        if (_owner.GlobalPosition.DistanceTo(target) <= PositionTolerance) return Travel.Reached;
        return hit == null ? Travel.Moving : Travel.Blocked;
    }

    private void Align(float delta)
    {
        const float alignRadiansPerSecond = 11f;
        var railBack = _ladder.GlobalBasis.Z;
        float facing = Mathf.Atan2(railBack.X, railBack.Z);
        var rotation = _owner.GlobalRotation;
        rotation.Y = Mathf.RotateToward(rotation.Y, facing, alignRadiansPerSecond * delta);
        _owner.GlobalRotation = rotation;
        var travel = TravelTo(_ladder.RailEnd(_end), _ladder.TransferSpeed * delta);
        if (travel == Travel.Reached) _phase = Phase.Climb;
        else if (travel == Travel.Blocked && HasSupport(_owner.GlobalPosition)) Reset();
    }

    private void Climb(float forward, float delta)
    {
        if (Mathf.IsZeroApprox(forward)) return;
        var end = forward > 0 ? PatrolLadder.End.Top : PatrolLadder.End.Bottom;
        float height = (_owner.GlobalPosition - _ladder.RailAt(0f)).Dot(_ladder.GlobalBasis.Y.Normalized());
        float cadence = 1f - RungSpeedVariation * Mathf.Cos(Mathf.Tau * height / _ladder.RungSpacing);
        var travel = TravelTo(_ladder.RailEnd(end), Mathf.Abs(forward) * _ladder.ClimbSpeed * cadence * delta);
        if (travel != Travel.Reached || !HasSupport(_ladder.LandingFeet(end))) return;
        if (!PathClear(_ladder.TransferEnd(end))) return;
        _end = end;
        _landing = AtLanding(_ladder.LandingFeet(end));
        _phase = Phase.StepOntoLanding;
    }

    private void StepOntoLanding(float forward, float delta)
    {
        bool reversing = _end == PatrolLadder.End.Top ? forward < 0f : forward > 0f;
        if (reversing || !HasSupport(_ladder.LandingFeet(_end)))
        {
            _phase = Phase.AlignToRail;
            return;
        }
        var travel = TravelTo(_ladder.TransferEnd(_end), _ladder.TransferSpeed * delta);
        if (travel == Travel.Reached) Reset();
        else if (travel == Travel.Blocked) _phase = Phase.AlignToRail;
    }
}
