using Godot;

public partial class PatrolPlayer
{
    private const float UpwardFovStartDegrees = 35f;
    private const float UpwardFovFullDegrees = 56f;
    private const float UpwardFovDegrees = 3.2f;
    private const float HookFovDegrees = 1.8f;
    private const float CompassFovDegrees = 2.5f;
    private const float FramingResponse = 5.5f;
    private float _framingFov;

    private float AdvanceFramingFov(float delta, float authoredPitch)
    {
        if (Comfort.ReducedMotion || !HasControlInput || PresentingBoatTransfer || (!Piloting && CurrentMedium != Medium.Land))
            return _framingFov = 0f;

        // Compose from player aim so that wave motion, head motion and the scope do not drive a zoom feedback loop.
        float up = Mathf.InverseLerp(UpwardFovStartDegrees, UpwardFovFullDegrees, Mathf.RadToDeg(authoredPitch));
        float clearView = (1f - HookViewBlend) * (1f - _panelViewWeight) * (1f - TelescopeRaise) * (1f - CompassRaise);
        float target = Mathf.SmoothStep(0f, 1f, up) * UpwardFovDegrees * clearView
            - HookViewBlend * HookFovDegrees - CompassRaise * CompassFovDegrees;
        _framingFov = Mathf.Lerp(_framingFov, target, 1f - Mathf.Exp(-FramingResponse * delta));
        return _framingFov;
    }
}
