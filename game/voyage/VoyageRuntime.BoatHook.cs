using Godot;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const float HookRackReach = 1.65f;
    private const float RackFacingCosine = .77f;
    private const float SalvageFacingCosine = .93f;
    private const float HookReachTolerance = .21f;
    private const float MaximumHookingSpeed = .8f;
    private BoatHook _boatHook;
    private Marker3D _hookRack;
    private bool _hookPressQueued;

    internal bool CarryingBoatHook => _boatHook.Carried;
    private float SalvageHookReach => _boatHook.MaximumReach + HookReachTolerance;

    private void PrepareBoatHook()
    {
        _hookRack = _boat.GetNode<Marker3D>("Deck/BoatHookRack");
        _boatHook = _hookRack.GetNode<BoatHook>("BoatHook");
    }

    private void PresentBoatHook()
    {
        if (CarryingBoatHook) _boatHook.GlobalTransform = _boatHook.AimPose(_player.Lens.GetGlobalTransformInterpolated());
    }

    private void ResetBoatHookInterpolation()
    {
        if (CarryingBoatHook) _boatHook.GlobalTransform = _boatHook.AimPose(_player.Lens.GlobalTransform);
        _boatHook.ResetPhysicsInterpolation();
    }

    private bool CanCarryBoatHook() => !_player.Piloting && !_player.IsDebugFlying &&
        _player.CurrentMedium == SurveyWalker.Medium.Land && !_player.IsClimbing &&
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
        if (_flotsam == null) return default;
        var point = _hookRack.GlobalPosition;
        var choice = AimAt(CarryingBoatHook ? Kind.ReturnBoatHook : Kind.TakeBoatHook, _hookRack, point, "boat-hook-rack");
        return choice.DistanceSquared <= HookRackReach * HookRackReach && choice.Facing >= RackFacingCosine &&
            ClearHookRay(_player.Lens.GlobalPosition, point) ? choice : default;
    }

    private void StepBoatHook(float delta)
    {
        if (!CarryingBoatHook) return;
        if (!CanCarryBoatHook())
        {
            ReturnBoatHook();
            return;
        }
        if (!AllowsHandInput || !IsAboard()) CancelBoatHookAttempt();
        if (_hookPressQueued)
        {
            _hookPressQueued = false;
            if (!BeginOffshoreHook()) NotifyPlayer(UiText.Label("UI_BOAT_HOOK_NO_SALVAGE"));
        }
        if (_offshoreHookId != 0) StepOffshoreHook(delta);
        else _boatHook.Step(delta, extending: false);
    }

    private bool CanAimHook(Vector3 at, CollisionObject3D endpoint)
    {
        Vector3 eye = _player.Lens.GlobalPosition;
        Vector3 offset = at - eye;
        return offset.LengthSquared() <= SalvageHookReach * SalvageHookReach &&
            (-_player.Lens.GlobalBasis.Z).Dot(offset.Normalized()) >= SalvageFacingCosine &&
            ClearHookRay(eye, at, endpoint);
    }

    private bool HookingSpeedAllowed(Vector3 velocity) =>
        Xz(_boat.LinearVelocity - velocity).LengthSquared() <= MaximumHookingSpeed * MaximumHookingSpeed;

    private bool ClearHookRay(Vector3 from, Vector3 to, CollisionObject3D endpoint = null)
    {
        var exclude = new Godot.Collections.Array<Rid> { _player.GetRid() };
        using var nativeExclude = (Godot.Collections.Array)exclude;
        using var query = PhysicsRayQueryParameters3D.Create(from, to, _player.CollisionMask, exclude);
        query.HitFromInside = true;
        using var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        return hit.Count == 0 || endpoint != null && hit["collider"].AsGodotObject() == endpoint;
    }
}
