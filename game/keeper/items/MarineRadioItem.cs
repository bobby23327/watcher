using Godot;
using System;

public partial class MarineRadioItem : HandheldItem
{
    private StandardMaterial3D _indicator;
    private Color _standby;
    private const int IndicatorSurface = 1;

    public override void _Ready()
    {
        var model = GetNode<MeshInstance3D>("Model/Housing");
        var imported = model.GetActiveMaterial(IndicatorSurface) as StandardMaterial3D
            ?? throw new InvalidOperationException("The marine radio needs its pilot lamp surface.");
        _indicator = (StandardMaterial3D)imported.Duplicate();
        model.SetSurfaceOverrideMaterial(IndicatorSurface, _indicator);
        _standby = _indicator.Emission;
    }

    protected override void OnUseChanged(bool pressed)
    {
        _indicator.Emission = pressed ? new Color(1, .025f, .004f) : _standby;
        _indicator.EmissionEnergyMultiplier = pressed ? 3 : 1;
    }
}
