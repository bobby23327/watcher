using Godot;

public partial class ShipsClock : Node3D
{
    public const float MinutesPerRevolution = 60.0f;
    public const float MinutesPerHalfDay = 720.0f;
    private Node3D _minute;
    private Node3D _hour;
    private float _minuteNoon;
    private float _hourNoon;

    public override void _Ready()
    {
        _minute = GetNode<Node3D>("ShipsClock/MinuteHand");
        _hour = GetNode<Node3D>("ShipsClock/HourHand");
        _minuteNoon = _minute.Rotation.Z;
        _hourNoon = _hour.Rotation.Z;
    }

    public void ShowTime(int minute)
    {
        _minute.Rotation = _minute.Rotation with { Z = _minuteNoon - Mathf.Tau * (minute % MinutesPerRevolution) / MinutesPerRevolution };
        _hour.Rotation = _hour.Rotation with { Z = _hourNoon - Mathf.Tau * (minute % MinutesPerHalfDay) / MinutesPerHalfDay };
    }
}
