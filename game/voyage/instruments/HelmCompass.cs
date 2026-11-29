using Godot;
using System;

public partial class HelmCompass : Node3D
{
    private const float CardResponse = 7f;

    [Export] public Node3D HeadingSource { get; set; }

    private Node3D _card;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(HeadingSource);
        _card = GetNode<Node3D>("Card");
        _card.Rotation = Vector3.Back * Heading();
    }

    public override void _PhysicsProcess(double delta)
    {
        float blend = 1f - Mathf.Exp(-CardResponse * (float)delta);
        _card.Rotation = Vector3.Back * Mathf.LerpAngle(_card.Rotation.Z, Heading(), blend);
    }

    private float Heading()
    {
        // The compass card turns counterclockwise as the bow turns east from chart north (-Z).
        var bow = -HeadingSource.GlobalBasis.Z;
        return Mathf.Atan2(bow.X, -bow.Z);
    }
}
