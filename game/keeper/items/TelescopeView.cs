using Godot;
using System;

// What the eye sees through the raised telescope this frame.
// Aim is the objective's tangent offset from the lens axis; Polarizer is the ring's eased turn, 0 clear to 1 yellow.
internal readonly record struct TelescopeTide(float Level, float Excursion);
internal readonly record struct TelescopeSight(float Raise, Vector2 Aim, Vector2 PupilShift, float FovDegrees, Camera3D.KeepAspectEnum KeepAspect,
    float Polarizer, TelescopeFilter Filter, TelescopeTide? Tide, string RingControls, TelescopeGlassEffects Effects = default);

// Projects the field stop and graticule over the patrol camera's magnified frame.
public partial class TelescopeView : CanvasLayer
{
    // Field stop radius as a fraction of the shorter screen dimension.
    private const float FieldRadius = .44f;
    private const float CupBeginsAt = .32f;
    private static readonly StringName EyeCup = "eye_cup", FieldCenter = "field_center", FieldExtent = "field_extent",
        PupilShift = "pupil_shift", Polarizer = "polarizer", Defocus = "defocus", Condensation = "condensation",
        Dispersion = "dispersion";
    private ShaderMaterial _glass;
    private TelescopeReticle _reticle;
    private TelescopeGlassEffects _effects;

    public override void _Ready()
    {
        _glass = GetNode<ColorRect>("Glass").Material as ShaderMaterial
            ?? throw new InvalidOperationException("The telescope eyepiece needs its glass shader.");
        _reticle = GetNode<TelescopeReticle>("Reticle");
        Visible = false;
    }

    internal void Present(TelescopeSight sight)
    {
        if (sight.Raise <= CupBeginsAt) { Conceal(); return; }
        if (!float.IsFinite(sight.FovDegrees) || sight.FovDegrees <= 0 || sight.FovDegrees >= 180)
            throw new ArgumentOutOfRangeException(nameof(sight), sight.FovDegrees, "The lens field must be a real angle.");
        var size = GetViewport().GetVisibleRect().Size;
        if (size.X <= 0 || size.Y <= 0) { Conceal(); return; }
        float fovAxis = sight.KeepAspect == Camera3D.KeepAspectEnum.Height ? size.Y : size.X;
        float pixelsPerTangent = fovAxis * .5f / Mathf.Tan(Mathf.DegToRad(sight.FovDegrees) * .5f);
        var center = size * .5f + sight.Aim * pixelsPerTangent;
        float radius = FieldRadius * Mathf.Min(size.X, size.Y);
        _glass.SetShaderParameter(EyeCup, EyeCupAt(sight.Raise));
        _glass.SetShaderParameter(FieldCenter, center / size);
        _glass.SetShaderParameter(FieldExtent, new Vector2(radius, radius) / size);
        _glass.SetShaderParameter(PupilShift, sight.PupilShift);
        _glass.SetShaderParameter(Polarizer, sight.Polarizer);
        PresentEffects(sight.Effects);
        _reticle.Present(new(center, pixelsPerTangent * TelescopeReticle.MilTangent, radius,
            sight.Raise, sight.Filter, sight.Tide, sight.RingControls));
        Visible = true;
    }

    internal static float EyeCupAt(float raise) => Mathf.SmoothStep(CupBeginsAt, TelescopeItem.SeatedAtEye, raise);

    private void PresentEffects(TelescopeGlassEffects effects)
    {
        if (_effects.Defocus != effects.Defocus) _glass.SetShaderParameter(Defocus, effects.Defocus);
        if (_effects.Condensation != effects.Condensation) _glass.SetShaderParameter(Condensation, effects.Condensation);
        if (_effects.Dispersion != effects.Dispersion) _glass.SetShaderParameter(Dispersion, effects.Dispersion);
        _effects = effects;
    }

    internal void Conceal() => Visible = false;
}
