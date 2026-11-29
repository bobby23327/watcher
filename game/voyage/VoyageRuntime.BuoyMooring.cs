using Godot;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const float HookRackReach = 1.65f;
    private const float RingCatchRadius = .21f;
    private const float RingOuterRadius = .325f * VoyageBuoyPlacement.ModelScale;
    private const float RingFacingCosine = .93f;
    private const float RackFacingCosine = .77f;
    private const float LockerReach = 3.4f;
    private const float LockerFacingCosine = .83f;
    private const float InitialRopeSlack = 1f;
    private const float MaximumHookingSpeed = .8f;
    private BoatHook _boatHook;
    private Marker3D _hookRack;
    private BoatMooringRope _buoyRope;
    private string _hookAttemptId;
    private bool _hookPressQueued;

    internal bool CarryingBoatHook => _boatHook.Carried;
    internal string TiedBuoyId => _boat.TiedBuoyId;
    internal float BuoyMooringTension => _boat.BuoyMooringTension;
    private float RingSearchReach => _boatHook.MaximumReach + RingCatchRadius;

    private void PrepareBuoyMooring()
    {
        _hookRack = _boat.GetNode<Marker3D>("Deck/BoatHookRack");
        _boatHook = _hookRack.GetNode<BoatHook>("BoatHook");
        _buoyRope = new();
        AddChild(_buoyRope.Node);
    }

    private void StepBuoyMooring(float delta)
    {
        if (CarryingBoatHook && !CanCarryBoatHook()) ReturnBoatHook();
        if (CarryingBoatHook) StepBoatHook(delta);
        if (TiedBuoyId == null) return;
        var ring = _buoys.RequireMooring(TiedBuoyId);
        _boat.ApplyBuoyTether(ring.Position, ring.Velocity);
    }

    private void PresentBuoyMooring()
    {
        if (CarryingBoatHook) _boatHook.GlobalTransform = _boatHook.AimPose(_player.Lens.GetGlobalTransformInterpolated());
        if (TiedBuoyId == null)
        {
            _buoyRope.Node.Hide();
            return;
        }
        var ring = _buoys.RequireMooring(TiedBuoyId);
        var interpolatedRing = ring.Body.GetGlobalTransformInterpolated() * ring.Body.ToLocal(ring.Position);
        var cleat = _boat.MooringCleat.GetGlobalTransformInterpolated().Origin;
        _buoyRope.Present(cleat, interpolatedRing, _boat.BuoyRopeLength);
    }

    private void ResetBuoyMooringInterpolation()
    {
        if (CarryingBoatHook) _boatHook.GlobalTransform = _boatHook.AimPose(_player.Lens.GlobalTransform);
        _boatHook.ResetPhysicsInterpolation();
        _buoyRope.Node.ResetPhysicsInterpolation();
    }

    private bool CanCarryBoatHook() => !_player.Piloting && !_player.IsDebugFlying &&
        _player.CurrentMedium == SurveyWalker.Medium.Land && _player.CurrentMovement != PatrolPlayer.Movement.Climbing &&
        (IsAboard() || _boat.SupportsDeckStance(_player.GlobalPosition));

    internal bool HandleBoatHookUse(KeeperHand hand, bool pressed)
    {
        if (!CarryingBoatHook) return false;
        if (hand == KeeperHand.Left)
        {
            if (pressed) _hookPressQueued = true;
            else CancelBoatHookAttempt();
        }
        return true;
    }

    internal void CancelBoatHookAttempt()
    {
        _hookPressQueued = false;
        _hookAttemptId = null;
        _offshoreHookId = 0;
    }

    private void ReturnBoatHook()
    {
        CancelBoatHookAttempt();
        _boatHook.ReturnToRack();
    }

    internal bool TryBoatHookContact(KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (!CarryingBoatHook) return false;
        contact = _boatHook.Grip(hand, _boatHook.AimPose(_player.Lens.GetGlobalTransformInterpolated()));
        return true;
    }

    private PatrolInteractionChoice BoatHookChoice()
    {
        var point = _hookRack.GlobalPosition;
        var choice = AimAt(CarryingBoatHook ? Kind.ReturnBoatHook : Kind.TakeBoatHook, _hookRack, point, "boat-hook-rack");
        return choice.DistanceSquared <= HookRackReach * HookRackReach && choice.Facing >= RackFacingCosine &&
            ClearHookRay(_player.Lens.GlobalPosition, point) ? choice : default;
    }

    private PatrolInteractionChoice LockerChoice()
    {
        if (TiedBuoyId == null) return default;
        var ring = _buoys.RequireMooring(TiedBuoyId);
        var point = _buoys.LockerPosition(ring.Id);
        var choice = AimAt(Kind.ReadBuoyLocker, ring.Body, point, ring.Id);
        return choice.DistanceSquared <= LockerReach * LockerReach && choice.Facing >= LockerFacingCosine &&
            ClearHookRay(_player.Lens.GlobalPosition, point, ring.Body) ? choice : default;
    }

    private void StepBoatHook(float delta)
    {
        bool canHook = AllowsHandInput && IsAboard() && _boat.Mooring == BoatMooring.Free;
        if (!canHook) CancelBoatHookAttempt();
        if (_hookPressQueued) BeginHookAttempt();
        if (_offshoreHookId != 0)
        {
            StepOffshoreHook(delta);
            return;
        }
        if (_hookAttemptId == null)
        {
            _boatHook.Step(delta, extending: false);
            return;
        }
        var ring = _buoys.RequireMooring(_hookAttemptId);
        if (!CanAimAt(ring))
        {
            CancelBoatHookAttempt();
            return;
        }
        _boatHook.Step(delta, extending: true);
        if (_boatHook.PointingAlongSight) TryCatchRing(ring);
    }

    private void BeginHookAttempt()
    {
        _hookPressQueued = false;
        if (!_buoys.TryFindMooring(_player.Lens.GlobalPosition, RingSearchReach, out var ring) || !CanAimAt(ring))
        {
            if (!BeginOffshoreHook()) NotifyPlayer(_flotsam == null ? "请靠近浮标，在前甲板瞄准系泊环" : "请在前甲板瞄准系泊环或来物的回收点");
            return;
        }
        if (!HookingSpeedAllowed(ring.Velocity))
        {
            NotifyPlayer("船速过快  ·  请先减速");
            return;
        }
        _hookAttemptId = ring.Id;
    }

    private void TryCatchRing(VoyageBuoyRing ring)
    {
        var pose = _boatHook.AimPose(_player.Lens.GlobalTransform);
        if (_boatHook.Throat(pose).DistanceSquaredTo(ring.Position) > RingCatchRadius * RingCatchRadius ||
            !ClearHookRay(pose.Origin, ring.Position, ring.Body, RingOuterRadius)) return;
        CancelBoatHookAttempt();
        if (!HookingSpeedAllowed(ring.Velocity))
        {
            NotifyPlayer("船速过快  ·  请先减速");
            return;
        }
        float gap = Xz(_boat.MooringCleat.GlobalPosition - ring.Position).Length();
        _boat.TieToBuoy(ring.Id, Mathf.Clamp(gap + InitialRopeSlack,
            SurveyBoat.MinimumBuoyRopeLength, SurveyBoat.MaximumBuoyRopeLength));
        _tiedBerth = null;
        NotifyPlayer(_player.ShowButtonHints ? "已系泊浮标  ·  T 解缆" : "已系泊浮标");
    }

    private bool CanAimAt(VoyageBuoyRing ring) => CanAimHook(ring.Position, ring.Body, RingOuterRadius);

    private bool CanAimHook(Vector3 at, CollisionObject3D endpoint, float endpointRadius = float.PositiveInfinity)
    {
        Vector3 eye = _player.Lens.GlobalPosition;
        Vector3 offset = at - eye;
        return offset.LengthSquared() <= RingSearchReach * RingSearchReach &&
            (-_player.Lens.GlobalBasis.Z).Dot(offset.Normalized()) >= RingFacingCosine &&
            ClearHookRay(eye, at, endpoint, endpointRadius);
    }

    private bool HookingSpeedAllowed(Vector3 velocity) =>
        Xz(_boat.LinearVelocity - velocity).LengthSquared() <= MaximumHookingSpeed * MaximumHookingSpeed;

    private bool ClearHookRay(Vector3 from, Vector3 to, CollisionObject3D endpoint = null,
        float endpointRadius = float.PositiveInfinity)
    {
        var exclude = new Godot.Collections.Array<Rid> { _player.GetRid() };
        using var nativeExclude = (Godot.Collections.Array)exclude;
        using var query = PhysicsRayQueryParameters3D.Create(from, to, _player.CollisionMask, exclude);
        query.HitFromInside = true;
        using var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count == 0 || endpoint != null && hit["collider"].AsGodotObject() == endpoint &&
            hit["position"].AsVector3().DistanceSquaredTo(to) <= endpointRadius * endpointRadius;
    }
}
