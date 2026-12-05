using Godot;

public partial class PatrolPlayer
{
    private KeeperBody _keeper;
    private KeeperBoatTransfer _boatTransfer;
    private Vector3 _helmExitLocalFeet;
    internal bool PresentingBoatTransfer => _boatTransfer.Active;
    internal bool LeavingHelm => _boatTransfer.Active && _boatTransfer.Action == KeeperBoatAction.LeaveHelm;
    internal ref readonly KeeperBoatTransfer BoatTransfer => ref _boatTransfer;

    internal void AnimateHelmEntry(SurveyBoat boat, float pitch)
    {
        var start = CaptureBoatTransfer(boat);
        TakeHelm(boat.Seat, boat.Seat.GlobalRotation.Y, pitch);
        StartBoatTransfer(boat, KeeperBoatAction.SitAtHelm, start, SeatedBoatView(boat));
    }

    internal void AnimateHelmExit()
    {
        if (!Piloting || PresentingBoatTransfer) return;
        var boat = _helmBoat;
        if (!TryFindHelmExit(boat, out var feet))
        {
            _interaction?.PresentBlockedHelmExit();
            return;
        }
        var start = CaptureBoatTransfer(boat);
        CancelInteractions();
        ResetDeckGrips();
        ReleaseHelmGrips();
        _helmExitLocalFeet = boat.ToLocal(feet);
        StartBoatTransfer(boat, KeeperBoatAction.LeaveHelm, start, StandingOnDeckView(boat));
    }

    private KeeperBoatView CaptureBoatTransfer(SurveyBoat boat)
    {
        _keeper.CaptureBoatTransfer();
        var toBoat = boat.GetGlobalTransformInterpolated().AffineInverse();
        return new(toBoat * _keeper.GetGlobalTransformInterpolated(), toBoat * Lens.GetGlobalTransformInterpolated());
    }

    private void StartBoatTransfer(SurveyBoat boat, KeeperBoatAction action, KeeperBoatView from, KeeperBoatView to)
    {
        _boatTransfer = new(boat, action, from, to);
        Lens.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.On;
        PresentBoatTransfer(0f);
        ResetPhysicsInterpolation();
    }

    private void StepBoatTransfer(float delta)
    {
        if (!_boatTransfer.Active) return;
        if (!_boatTransfer.Valid)
        {
            FinishBoatTransfer();
            return;
        }
        var boat = _boatTransfer.Boat;
        bool leaving = LeavingHelm;
        if (!_boatTransfer.Advance(delta))
        {
            if (leaving) CompleteHelmExit(boat);
            else CompleteHelmEntry();
            return;
        }
        _boatTransfer.SetDestination(leaving ? StandingOnDeckView(boat) : SeatedBoatView(boat));
        PresentBoatTransfer(_boatTransfer.Progress(1f));
    }

    private void CompleteHelmEntry()
    {
        FinishBoatTransfer();
        SettleHelmView(_helm.GlobalPosition, -1f);
    }

    private KeeperBoatView SeatedBoatView(SurveyBoat boat)
    {
        var toBoat = boat.GlobalTransform.AffineInverse();
        return new(toBoat * GlobalTransform, toBoat * Lens.GlobalTransform);
    }

    private KeeperBoatView StandingOnDeckView(SurveyBoat boat)
    {
        var toBoat = boat.GlobalBasis.Inverse();
        var facing = toBoat * new Basis(Vector3.Up, boat.Seat.GlobalRotation.Y);
        return new(new(facing, _helmExitLocalFeet), new(facing, _helmExitLocalFeet + toBoat * (Vector3.Up * EyeHeight)));
    }

    private bool TryFindHelmExit(SurveyBoat boat, out Vector3 feet)
    {
        feet = default;
        if (!FootContacts.TryPlant(this, boat.DeckExit.GlobalPosition, out var floor) || floor.Collider != boat ||
            !boat.SupportsDeckStance(floor.Position) || !HasStandingRoom(floor.Position)) return false;
        feet = floor.Position;
        return true;
    }

    private void CompleteHelmExit(SurveyBoat boat)
    {
        if (TryFindHelmExit(boat, out var feet) && TrySetDownOnDeck(boat, feet)) return;
        FinishBoatTransfer();
        _interaction?.PresentBlockedHelmExit();
    }

    private bool TrySetDownOnDeck(SurveyBoat boat, Vector3 feet)
    {
        float seatedYaw = VoyageYaw, seatedPitch = _pitch;
        PlaceVoyager(feet + Vector3.Up * PlacementFloorClearance, boat.Seat.GlobalRotation.Y, 0f, Vector3.Zero);
        // Establish moving-floor contact in this physics step, before the hull can move away.
        _collider.Disabled = false;
        ForceUpdateTransform();
        if (!TryAcquirePlatformFloor(boat))
        {
            _collider.Disabled = true;
            TakeHelm(boat.Seat, seatedYaw, seatedPitch);
            return false;
        }
        CurrentMovement = Movement.Standing;
        _view.Reset();
        ResetPhysicsInterpolation();
        ResetEyeHistory();
        RefreshResetEyeClearance();
        PresentNeutral();
        return true;
    }

    private void FinishBoatTransfer()
    {
        ClearBoatTransfer();
        if (Piloting) Lens.Transform = SeatedView();
        else PresentNeutral();
    }

    private void PresentBoatTransfer(float phase)
    {
        var pose = _boatTransfer.Sample(phase);
        var deck = _boatTransfer.Boat.GlobalTransform;
        _keeper.Transform = GlobalTransform.AffineInverse() * deck * pose.Body;
        Lens.GlobalTransform = deck * pose.Eye;
    }

    private void ClearBoatTransfer()
    {
        if (!_boatTransfer.Active) return;
        _boatTransfer = default;
        _keeper.Transform = Transform3D.Identity;
        Lens.PhysicsInterpolationMode = Piloting ? PhysicsInterpolationModeEnum.On : PhysicsInterpolationModeEnum.Off;
    }
}
