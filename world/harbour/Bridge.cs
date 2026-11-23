using Godot;

public partial class Bridge : Node3D, IEnvironmentPlayback
{
    public float EnvironmentRate { private get; set; } = 1;
    [Export(PropertyHint.Range, "0.0,35.0,0.5")]
    public float StormLampSwingDegrees { get; set; } = 20.0f;
    [Export(PropertyHint.Range, "0.2,6.0,0.1")]
    public float LampPeriodSeconds { get; set; } = 2.3f;
    private Node3D _lamp;
    private Node3D _salt;
    private float _swingDegrees = 3.0f;
    private float _phase = 0.0f;

    public override void _Ready()
    {
        _lamp = GetNode<Node3D>("LanternPivot");
        _salt = GetNode<Node3D>("AnomalySalt");
    }

    public void SetStorm(bool storm)
    {
        _swingDegrees = storm ? StormLampSwingDegrees : 3.0f;
    }

    public void ShowSalt(bool active)
    {
        _salt.Visible = active;
        if (active)
        {
            _swingDegrees = 0.0f;
        }
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds * EnvironmentRate;
        _phase = (_phase + delta * Mathf.Tau / LampPeriodSeconds) % Mathf.Tau;
        _lamp.Rotation = _lamp.Rotation with { Z = Mathf.DegToRad(_swingDegrees) * Mathf.Sin(_phase) };
    }
}
