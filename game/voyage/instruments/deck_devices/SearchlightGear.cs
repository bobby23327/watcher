using Godot;

internal struct SearchlightGear(float angle)
{
    private bool _engaged;
    private float _slack;
    internal float Angle { get; private set; } = angle;

    internal void Turn(float travel, float minimum, float maximum)
    {
        if (travel == 0) return;
        float backlash = BoatDeckDevices.Backlash;
        if (!_engaged)
        {
            _slack = travel > 0 ? backlash : 0;
            _engaged = true;
        }
        float driver = _slack + travel;
        _slack = Mathf.Clamp(driver, 0, backlash);
        Angle = Mathf.Clamp(Angle + (driver - _slack), minimum, maximum);
    }
}
