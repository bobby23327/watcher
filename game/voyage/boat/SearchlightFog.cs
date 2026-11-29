using Godot;
using System;

public partial class SearchlightFog : FogVolume
{
    public override void _Ready()
    {
        var light = GetParent<SpotLight3D>();
        float reach = light.SpotRange;
        if (!float.IsFinite(reach) || reach <= 0f || light.SpotAngle is not (> 0f and < 90f))
            throw new InvalidOperationException("Searchlight fog requires a finite spotlight cone.");
        float diameter = 2f * reach * Mathf.Tan(Mathf.DegToRad(light.SpotAngle));
        Position = Vector3.Forward * (reach * 0.5f);
        Size = new(diameter, diameter, reach);
    }
}
