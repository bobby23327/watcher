public partial class PatrolPlayer
{
    private bool ViewMotionEnabled => HasControlInput && !Comfort.ReducedMotion;

    private void OnViewLanding(float speed)
    {
        if (ViewMotionEnabled && !PresentingBoatTransfer) _view.Land(speed);
    }

    private void OnViewStride(AudibleStride stride)
    {
        if (ViewMotionEnabled && !PresentingBoatTransfer) _view.Step(stride.Stride);
    }

    private void ResetCameraMicroMotion()
    {
        _view.ResetMotion();
        ResetHelmMicroMotion();
    }
}
