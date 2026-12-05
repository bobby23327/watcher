using Godot;
using Watcher.Domain.Equipment;

public partial class Bridge : Node3D, IEnvironmentPlayback
{
    public float EnvironmentRate { private get; set; } = 1;
    [Export(PropertyHint.Range, "0.0,35.0,0.5")]
    public float StormLampSwingDegrees { get; set; } = 20.0f;
    [Export(PropertyHint.Range, "0.2,6.0,0.1")]
    public float LampPeriodSeconds { get; set; } = 2.3f;
    private Node3D _lamp;
    private Node3D _salt;
    private const float BreezeLampSwingDegrees = 3f;
    private float _swingDegrees = BreezeLampSwingDegrees;
    private float _phase = 0.0f;

    public override void _Ready()
    {
        _lamp = GetNode<Node3D>("LanternPivot");
        _salt = GetNode<Node3D>("AnomalySalt");
    }

    internal void ApplyRigging(WindMotion motion, bool saltDeposits)
    {
        _swingDegrees = motion.At(BreezeLampSwingDegrees, StormLampSwingDegrees);
        _salt.Visible = saltDeposits;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds * EnvironmentRate;
        _phase = (_phase + delta * Mathf.Tau / LampPeriodSeconds) % Mathf.Tau;
        float swing = Mathf.DegToRad(_swingDegrees) * Mathf.Sin(_phase);
        var angles = _lamp.Rotation;
        if (angles.Z != swing) _lamp.Rotation = angles with { Z = swing };
    }
}
