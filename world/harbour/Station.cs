using Godot;

public partial class Station : Node3D
{
    [Export(PropertyHint.Range, "0.0,30.0,0.5")]
    public float OilskinStormTwistDegrees { get; set; } = 12.0f;
    [Export(PropertyHint.Range, "0.1,5.0,0.1")]
    public float GustPeriodSeconds { get; set; } = 1.9f;
    private Node3D _coat;
    private GpuParticles3D _exhaust;
    private float _twistDegrees = 4.0f;
    private float _phase = 0.0f;

    public override void _Ready()
    {
        _coat = GetNode<Node3D>("Clothesline/Oilskin");
        _exhaust = GetNode<GpuParticles3D>("ExhaustOutlet/Steam");
    }

    public void SetStorm(bool storm)
    {
        _twistDegrees = storm ? OilskinStormTwistDegrees : 4.0f;
    }

    public void SetDeadCalm(bool calm)
    {
        _exhaust.SpeedScale = calm ? 0.25f : 1.0f;
        if (calm)
        {
            _twistDegrees = 0.0f;
        }
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        _phase = (_phase + delta * Mathf.Tau / GustPeriodSeconds) % Mathf.Tau;
        _coat.Rotation = _coat.Rotation with { X = Mathf.DegToRad(_twistDegrees) * Mathf.Sin(_phase) };
    }
}
