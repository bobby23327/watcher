using Godot;
using System;
using End = PatrolLadder.End;

internal sealed class PatrolClimb
{
    private enum Phase { Free, CrossingTowardRail, TowardRail, OnRail, CrossingTowardLanding, TowardLanding }
    private enum Travel { Moving, Reached, Blocked }
    private const float PositionTolerance = 0.003f;
    private const float SupportProbeAbove = 0.12f;
    private const float SupportProbeBelow = 0.16f;
    private const float RungSpeedVariation = 0.16f;
    private readonly PatrolPlayer _owner;
    private readonly Godot.Collections.Array<Rid> _exclude = new();
    private Phase _phase;
    private PatrolLadder _ladder;
    private End _end;
    private float _terminalHeight, _railYaw;
    private Vector3 _riderFeet;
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
        ? _ladder.PhaseAt(sample.Rider.Origin.Y) : RungPhase;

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
        sample = _ladder.Sample(_owner.GetGlobalTransformInterpolated(), _phase != Phase.OnRail,
            _end, _terminalHeight, _landing);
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
        if (!FollowLadder())
        {
            Reset();
            return false;
        }
        var ladder = _ladder;
        _owner.Velocity = Vector3.Zero;
        switch (_phase)
        {
            case Phase.CrossingTowardRail or Phase.TowardRail: ApproachRail(delta); break;
            case Phase.OnRail: TraverseRail(forward, delta); break;
            case Phase.CrossingTowardLanding or Phase.TowardLanding: ApproachLanding(forward, delta); break;
        }
        RememberLocalPose(ladder);
        return true;
    }

    private void RememberLocalPose(PatrolLadder ladder)
    {
        _riderFeet = ladder.LocalRiderFeet(_owner.GlobalPosition);
        if (Active && !_searchedLedge && _riderFeet.Y > ladder.Height - PatrolLadder.LedgeApproach) SampleLedge(ladder);
        RungPhase = ladder.PhaseAt(_riderFeet.Y);
    }

    private float RailYaw()
    {
        var back = _ladder.GlobalBasis.Z;
        return Mathf.Atan2(back.X, back.Z);
    }

    private bool FollowLadder()
    {
        // Use the last rail-local pose so an idle rider follows hull motion and a chart rebase equally.
        var target = _ladder.RiderTarget(_riderFeet);
        float reach = _ladder.EntryReach;
        if (_owner.GlobalPosition.DistanceSquaredTo(target) > reach * reach || TravelTo(target, reach) != Travel.Reached)
            return false;
        float yaw = RailYaw();
        if (_railYaw != yaw) _owner.RotateY(Mathf.AngleDifference(_railYaw, yaw));
        _railYaw = yaw;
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
        && InLadderScope(LadderScope(), _ladder);

    private static bool InLadderScope(Node scope, PatrolLadder ladder) =>
        scope is Main { Voyage: { } voyage, Station: { } station }
            ? ScopedSceneNodes.Contains(station, ladder) || ScopedSceneNodes.Contains(voyage, ladder)
            : ScopedSceneNodes.Contains(scope, ladder);

    private Node LadderScope()
    {
        for (Node node = _owner.GetParent(); node != null; node = node.GetParent())
        {
            if (node is WatchStation) return node;
            if (node is Main { Voyage: not null }) return node;
            if (node is IslandVisit visit) return visit.Station;
        }
        return _owner.GetParent();
    }

    private bool TryEnter()
    {
        bool swimming = _owner.CurrentMedium != SurveyWalker.Medium.Land;
        if (!swimming && !HasSupport(_owner.GlobalPosition)) return false;
        var scope = LadderScope();
        float nearest = float.PositiveInfinity;
        foreach (var node in _owner.GetTree().GetNodesInGroup(PatrolLadder.GroupName))
        {
            if (node is not PatrolLadder ladder || ladder.IsQueuedForDeletion()) continue;
            if (!InLadderScope(scope, ladder)) continue;
            ConsiderEnd(ladder, End.Bottom, swimming, ref nearest);
            if (!swimming) ConsiderEnd(ladder, End.Top, swimming, ref nearest);
        }
        if (_ladder == null) return false;
        _landing = AtLanding(_owner.GlobalPosition);
        _riderFeet = _ladder.LocalRiderFeet(_owner.GlobalPosition);
        _railYaw = RailYaw();
        _phase = _ladder.HasCrossing(_end) ? Phase.CrossingTowardRail : Phase.TowardRail;
        return true;
    }

    private void ConsiderEnd(PatrolLadder ladder, End end, bool swimming, ref float nearest)
    {
        if (swimming != ladder.OpensToWater(end)) return;
        float height = swimming ? Mathf.Clamp(ladder.LocalRiderFeet(_owner.GlobalPosition).Y, 0f, ladder.Height)
            : ladder.EndHeight(end);
        var landing = ladder.LandingFeet(end, height);
        float distance = _owner.GlobalPosition.DistanceSquaredTo(landing);
        if (distance > ladder.EntryReach * ladder.EntryReach || distance >= nearest || !ladder.FacesEntrance(_owner, end, height)) return;
        if (!swimming && !HasSupport(landing)) return;
        if (!PathClear(ladder, end, ladder.RailAt(height))) return;
        nearest = distance;
        _ladder = ladder;
        _end = end;
        _terminalHeight = height;
    }

    private bool PathClear(PatrolLadder ladder, End end, Vector3 target)
    {
        var start = _owner.GlobalTransform;
        if (!ladder.HasCrossing(end)) return PathClear(start, target);
        var crossing = ladder.CrossingTarget;
        if (!PathClear(start, crossing)) return false;
        start.Origin = crossing;
        return PathClear(start, target);
    }

    private bool PathClear(Transform3D start, Vector3 target)
    {
        var motion = target - start.Origin;
        return motion.LengthSquared() <= PositionTolerance * PositionTolerance
            || !_owner.TestMove(start, motion, null, _owner.SafeMargin);
    }

    private bool HasSupport(Vector3 feet)
    {
        using var query = PhysicsRayQueryParameters3D.Create(feet + Vector3.Up * SupportProbeAbove,
            feet + Vector3.Down * SupportProbeBelow, _owner.CollisionMask, _exclude);
        using var hit = _owner.GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count > 0 && hit["normal"].AsVector3().Dot(Vector3.Up) >= Mathf.Cos(_owner.FloorMaxAngle);
    }

    private Travel TravelTo(Vector3 target, float maxDistance)
    {
        var remaining = target - _owner.GlobalPosition;
        if (remaining.Length() <= PositionTolerance) return Travel.Reached;
        using var hit = _owner.MoveAndCollide(remaining.LimitLength(maxDistance), false, _owner.SafeMargin);
        if (_owner.GlobalPosition.DistanceTo(target) <= PositionTolerance) return Travel.Reached;
        return hit == null ? Travel.Moving : Travel.Blocked;
    }

    private void ApproachRail(float delta)
    {
        const float alignRadiansPerSecond = 11f;
        var rotation = _owner.GlobalRotation;
        rotation.Y = Mathf.RotateToward(rotation.Y, _railYaw, alignRadiansPerSecond * delta);
        _owner.GlobalRotation = rotation;
        bool crossing = _phase == Phase.CrossingTowardRail;
        var target = crossing ? _ladder.CrossingTarget : _ladder.RailAt(_terminalHeight);
        var travel = TravelTo(target, _ladder.TransferSpeed * delta);
        if (travel == Travel.Reached) _phase = crossing ? Phase.TowardRail : Phase.OnRail;
        else if (travel == Travel.Blocked) Reset();
    }

    private void TraverseRail(float forward, float delta)
    {
        if (Mathf.IsZeroApprox(forward)) return;
        var end = forward > 0 ? End.Top : End.Bottom;
        float height = Mathf.Clamp(_riderFeet.Y, 0f, _ladder.Height);
        bool afloat = _ladder.OpensToWater(end) && _owner.WaterDepth >= SurveyWalker.WaterlineAtChest;
        float target = afloat ? height : _ladder.EndHeight(end);
        float cadence = 1f - RungSpeedVariation * Mathf.Cos(2f * _ladder.PhaseAt(height));
        var travel = TravelTo(_ladder.RailAt(target), Mathf.Abs(forward) * _ladder.ClimbSpeed * cadence * delta);
        if (travel == Travel.Reached) BeginLanding(end, target);
    }

    private void BeginLanding(End end, float height)
    {
        var feet = _ladder.LandingFeet(end, height);
        if (!_ladder.OpensToWater(end) && !HasSupport(feet)) return;
        if (!PathClear(_ladder, end, _ladder.TransferEnd(end, height))) return;
        _end = end;
        _terminalHeight = height;
        _landing = AtLanding(feet);
        _phase = _ladder.HasCrossing(end) ? Phase.CrossingTowardLanding : Phase.TowardLanding;
    }

    private void ApproachLanding(float forward, float delta)
    {
        bool crossing = _phase == Phase.CrossingTowardLanding;
        var rollback = !crossing && _ladder.HasCrossing(_end) ? Phase.CrossingTowardRail : Phase.TowardRail;
        if (_end == End.Top ? forward < 0f : forward > 0f)
        {
            _phase = rollback;
            return;
        }
        var target = crossing ? _ladder.CrossingTarget : _ladder.TransferEnd(_end, _terminalHeight);
        var travel = TravelTo(target, _ladder.TransferSpeed * delta);
        if (travel == Travel.Blocked) _phase = rollback;
        if (travel != Travel.Reached) return;
        if (crossing) _phase = Phase.TowardLanding;
        else if (_ladder.OpensToWater(_end) || HasSupport(_ladder.LandingFeet(_end, _terminalHeight))) Reset();
        else _phase = rollback;
    }
}
