using Godot;

public partial class PatrolPlayer
{
    private KeeperBody _keeper;
    private KeeperBoatTransfer _boatTransfer;
    private (SurveyBoat Boat, float Pitch)? _helmAfterBoarding;
    internal bool PresentingBoatTransfer => _boatTransfer.Active;
    internal bool BoardingBoat => _boatTransfer.Active &&
        _boatTransfer.Action is KeeperBoatAction.BoardQuay or KeeperBoatAction.BoardLadder;
    internal ref readonly KeeperBoatTransfer BoatTransfer => ref _boatTransfer;

    internal void AnimateHelmEntry(SurveyBoat boat, float pitch)
    {
        if (BoardingBoat)
        {
            _helmAfterBoarding = (boat, pitch);
            return;
        }
        var start = CaptureBoatTransfer(boat);
        TakeHelm(boat.Seat, boat.Seat.GlobalRotation.Y, pitch);
        StartBoatTransfer(boat, KeeperBoatAction.SitAtHelm, start);
    }

    internal KeeperBoatView CaptureBoatTransfer(SurveyBoat boat)
    {
        _keeper.CaptureBoatTransfer();
        var toBoat = boat.GlobalTransform.AffineInverse();
        return new(toBoat * _keeper.GetGlobalTransformInterpolated(), toBoat * Lens.GetGlobalTransformInterpolated());
    }

    internal void StartBoatTransfer(SurveyBoat boat, KeeperBoatAction action, KeeperBoatView from, Marker3D ladder = null)
    {
        var toBoat = boat.GlobalTransform.AffineInverse();
        var to = new KeeperBoatView(toBoat * GlobalTransform, toBoat * Lens.GlobalTransform);
        _boatTransfer = new(boat, action, from, to, ladder);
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
        if (!_boatTransfer.Advance(delta))
        {
            var helm = _helmAfterBoarding;
            FinishBoatTransfer();
            if (HasControlInput && helm is { } next) AnimateHelmEntry(next.Boat, next.Pitch);
            return;
        }
        var toBoat = _boatTransfer.Boat.GlobalTransform.AffineInverse();
        var eye = Piloting ? Lens.GlobalTransform : NeutralView();
        _boatTransfer.SetDestination(new(toBoat * GlobalTransform, toBoat * eye));
        PresentBoatTransfer(_boatTransfer.Progress(1f));
    }

    private Transform3D NeutralView() => new(Basis.FromEuler(new(_pitch, LookYaw, 0f)),
        RenderEye(GlobalTransform, 1f, default));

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
        _helmAfterBoarding = null;
        if (!_boatTransfer.Active) return;
        _boatTransfer = default;
        _keeper.Transform = Transform3D.Identity;
        Lens.PhysicsInterpolationMode = Piloting ? PhysicsInterpolationModeEnum.On : PhysicsInterpolationModeEnum.Off;
    }
}
