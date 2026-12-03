using Godot;

[GlobalClass]
public partial class LiquidModalChoice : Button
{
    private const float Spring = 22f;
    private const float RestTolerance = 0.0001f;
    private static readonly Color Amber = new(1f, 0.70f, 0.43f);
    private float _glow, _speed;

    internal void AdvanceFeedback(float seconds, bool interactive, float motion)
    {
        float target = interactive && !Disabled
            ? IsPressed() ? 1f : HasFocus() || IsHovered() ? 0.72f : 0f
            : 0f;
        float distance = _glow - target;
        if (Mathf.Abs(distance) + Mathf.Abs(_speed) < RestTolerance) return;
        float slope = _speed + Spring * distance;
        float damping = Mathf.Exp(-Spring * seconds);
        _glow = target + (distance + slope * seconds) * damping;
        _speed = (_speed - Spring * slope * seconds) * damping;
        SelfModulate = Colors.White.Lerp(Amber, Mathf.Lerp(target, _glow, motion));
    }

    internal void ResetFeedback()
    {
        _glow = _speed = 0f;
        SelfModulate = Colors.White;
    }
}
