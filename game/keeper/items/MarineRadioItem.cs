using Godot;
using System;

public partial class MarineRadioItem : HandheldItem
{
    private StandardMaterial3D _indicator;
    private Color _standby;
    private const int IndicatorSurface = 1;
    private const float ButtonTravel = .0034f;
    private readonly Node3D[] _buttons = new Node3D[2];
    private readonly Vector3[] _rest = new Vector3[2];

    public override void _Ready()
    {
        var model = GetNode<MeshInstance3D>("Model/Housing");
        var imported = model.GetActiveMaterial(IndicatorSurface) as StandardMaterial3D
            ?? throw new InvalidOperationException("The marine radio needs its pilot lamp surface.");
        _indicator = (StandardMaterial3D)imported.Duplicate();
        model.SetSurfaceOverrideMaterial(IndicatorSurface, _indicator);
        _standby = _indicator.Emission;
        _buttons[0] = GetNode<Node3D>("Model/LeftTransmitKey");
        _buttons[1] = GetNode<Node3D>("Model/RightTransmitKey");
        for (int i = 0; i < _buttons.Length; i++) _rest[i] = _buttons[i].Position;
    }

    protected override void OnUseChanged(bool pressed)
    {
        _indicator.Emission = pressed ? new Color(1, .025f, .004f) : _standby;
        _indicator.EmissionEnergyMultiplier = pressed ? 3 : 1;
        OnThumbTravel(pressed ? ThumbPress : 0);
    }

    protected override void OnThumbTravel(float fraction)
    {
        float travel = fraction * ButtonTravel;
        _buttons[0].Position = _rest[0] + Vector3.Right * (UsingHand == KeeperHand.Left ? travel : 0);
        _buttons[1].Position = _rest[1] + Vector3.Left * (UsingHand == KeeperHand.Right ? travel : 0);
    }
}
