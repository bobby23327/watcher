using Godot;
using System;

// What the eye sees through the raised telescope this frame.
// Aim is the objective's tangent offset from the lens axis; Polarizer is the ring's eased turn, 0 clear to 1 yellow.
internal readonly record struct TelescopeTide(float Level, float Excursion);
internal readonly record struct TelescopeSight(float Raise, Vector2 Aim, float FovDegrees, Camera3D.KeepAspectEnum KeepAspect,
    float Polarizer, TelescopeFilter Filter, TelescopeTide? Tide, string RingControls);

// Screen overlay of the telescope eyepiece. It only filters the finished frame; the sea and sky are never touched.
public partial class TelescopeView : CanvasLayer
{
    // Field stop radius as a fraction of the screen height.
    private const float FieldRadius = .44f;
    private ShaderMaterial _glass;
    private TelescopeReticle _reticle;

    public override void _Ready()
    {
        _glass = GetNode<ColorRect>("Glass").Material as ShaderMaterial
            ?? throw new InvalidOperationException("The telescope eyepiece needs its glass shader.");
        _reticle = GetNode<TelescopeReticle>("Reticle");
        Visible = false;
    }

    internal void Present(TelescopeSight sight)
    {
        if (!float.IsFinite(sight.FovDegrees) || sight.FovDegrees <= 0 || sight.FovDegrees >= 180)
            throw new ArgumentOutOfRangeException(nameof(sight), sight.FovDegrees, "The lens field must be a real angle.");
        var size = GetViewport().GetVisibleRect().Size;
        if (size.X <= 0 || size.Y <= 0) { Conceal(); return; }
        float fovAxis = sight.KeepAspect == Camera3D.KeepAspectEnum.Height ? size.Y : size.X;
        float pixelsPerTangent = fovAxis * .5f / Mathf.Tan(Mathf.DegToRad(sight.FovDegrees) * .5f);
        var center = size * .5f + sight.Aim * pixelsPerTangent;
        _glass.SetShaderParameter("raise", sight.Raise);
        _glass.SetShaderParameter("field_center", center / size);
        _glass.SetShaderParameter("field_radius", FieldRadius);
        _glass.SetShaderParameter("aspect", size.X / size.Y);
        _glass.SetShaderParameter("polarizer", sight.Polarizer);
        _reticle.Present(new(center, pixelsPerTangent * TelescopeReticle.MilTangent, FieldRadius * size.Y,
            sight.Raise, sight.Filter, sight.Tide, sight.RingControls));
        Visible = true;
    }

    internal void Conceal() => Visible = false;
}
