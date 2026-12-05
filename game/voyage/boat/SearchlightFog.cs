using Godot;
using System;

public partial class SearchlightFog : FogVolume
{
    // Confine the box cross-section to the visible inner scatter cone (~22.3 deg half-angle),
    // trimming ~29% of unused Froxel volume while preserving the full 65 m axial reach and soft fringe.
    private const float ScatterConeRatio = 0.84f;
    private static readonly StringName ScatterEnvironment = "scatter_environment";

    private ShaderMaterial _material;
    private Vector4 _publishedEnvironment = new(-1f, -1f, -1f, -1f);

    public override void _Ready()
    {
        var light = GetParent<SpotLight3D>();
        float reach = light.SpotRange;
        if (!float.IsFinite(reach) || reach <= 0f || light.SpotAngle is not (> 0f and < 90f))
            throw new InvalidOperationException("Searchlight fog requires a finite spotlight cone.");
        float diameter = 2f * reach * Mathf.Tan(Mathf.DegToRad(light.SpotAngle)) * ScatterConeRatio;
        Position = Vector3.Forward * (reach * 0.5f);
        Size = new(diameter, diameter, reach);
        _material = Material as ShaderMaterial;
    }

    internal void ApplyEnvironment(float densityScale, float warmShift, float driftPhase)
    {
        if (_material == null) return;
        var packed = new Vector4(densityScale, warmShift, driftPhase, 0f);
        if (packed.DistanceSquaredTo(_publishedEnvironment) < 1e-6f) return;
        _publishedEnvironment = packed;
        _material.SetShaderParameter(ScatterEnvironment, packed);
    }
}
