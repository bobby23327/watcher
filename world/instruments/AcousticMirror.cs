using Godot;
using System;

[Tool]
public partial class AcousticMirror : Node3D
{
    public const float MinimumDepression = -25.0f;
    public const float MaximumDepression = 10.0f;
    private float _depressionDegrees = -7.0f;

    [Export(PropertyHint.Range, "-25,10,0.25,degrees")]
    public float DepressionDegrees
    {
        get => _depressionDegrees;
        set
        {
            if (!float.IsFinite(value) || value < MinimumDepression || value > MaximumDepression)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Elevation exceeds the trunnion stops.");
            _depressionDegrees = value;
            if (IsNodeReady())
            {
                Cradle.Rotation = Cradle.Rotation with { X = Mathf.DegToRad(value) };
            }
        }
    }
    public Node3D Cradle { get; private set; }
    public Node3D SaltBloom { get; private set; }

    public override void _Ready()
    {
        Cradle = GetNode<Node3D>("AzimuthAndDepression");
        SaltBloom = GetNode<Node3D>("AzimuthAndDepression/SaltBloom");
        Cradle.Rotation = Cradle.Rotation with { X = Mathf.DegToRad(DepressionDegrees) };
    }

    public void SetSaltBloom(bool active)
    {
        SaltBloom.Visible = active;
    }
}
