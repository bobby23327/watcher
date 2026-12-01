using Godot;
using System;

public partial class MaritimeLight
{
    private static readonly StringName FarSeaEnabled = "maritime_far_sea_enabled";
    private static readonly StringName SeaLevelKm = "maritime_sea_level_km";
    private static readonly StringName VisibilityProfile = "maritime_visibility_profile";
    private static readonly StringName NativeFogKm = "maritime_native_fog_km";
    private const float ClearVisibilityKm = 18f;
    private const float SquallVisibilityKm = 8f;
    private const float VisibilityContrast = 0.1f;
    private const float KilometresPerMetre = 0.001f;
    private float? _voyageSeaLevelKm;
    private bool _voyageVisibility;
    private Vector4 _publishedVisibility;
    private float _publishedNativeFogKm = -1f;

    internal float NavigationLightFogPerMetre => _voyageVisibility
        ? _publishedVisibility.W * KilometresPerMetre
        : Environment.FogEnabled ? Environment.FogDensity : 0f;

    private void PublishVoyageSeaGeometry(ShaderMaterial water, float seaLevelKm)
    {
        ArgumentNullException.ThrowIfNull(water);
        if (!float.IsFinite(seaLevelKm)) throw new ArgumentOutOfRangeException(nameof(seaLevelKm));
        if (_voyageSeaLevelKm == seaLevelKm) return;
        if (!_voyageSeaLevelKm.HasValue)
        {
            Clouds.SetShaderParameter(FarSeaEnabled, true);
            water.SetShaderParameter(FarSeaEnabled, true);
            _cloudRenderer?.Invalidate();
        }
        Clouds.SetShaderParameter(SeaLevelKm, seaLevelKm);
        water.SetShaderParameter(SeaLevelKm, seaLevelKm);
        _voyageSeaLevelKm = seaLevelKm;
    }

    internal void PublishVoyageVisibility(ShaderMaterial water, float seaLevelKm, float squall)
    {
        PublishVoyageSeaGeometry(water, seaLevelKm);
        if (_cloudRenderer == null) return;
        if (!_voyageVisibility) EnableVoyageVisibility();
        float opticalDepth = -Mathf.Log(VisibilityContrast);
        float extinction = opticalDepth * Mathf.Lerp(1f / ClearVisibilityKm, 1f / SquallVisibilityKm, squall);
        var tint = Environment.FogLightColor.SrgbToLinear() * Environment.FogLightEnergy;
        var profile = new Vector4(tint.R, tint.G, tint.B, extinction);
        float nativeKm = Environment.VolumetricFogEnabled ? Environment.VolumetricFogLength * KilometresPerMetre : 0f;
        PublishVisibilityUniforms(water, profile, nativeKm);
    }

    private void EnableVoyageVisibility()
    {
        if (_aerialPass == null)
        {
            _aerialPass = new MaritimeAerialPerspective();
            var effects = Compositor.CompositorEffects;
            int cloudIndex = effects.IndexOf(_cloudRenderer);
            if (cloudIndex < 0) throw new InvalidOperationException("Voyage visibility requires the main cloud compositor.");
            effects.Insert(cloudIndex, _aerialPass);
            Compositor.CompositorEffects = effects;
        }
        _voyageVisibility = true;
        UpdateAerialPerspective();
    }

    private void PublishVisibilityUniforms(ShaderMaterial water, Vector4 profile, float nativeKm)
    {
        if (profile != _publishedVisibility)
        {
            Clouds.SetShaderParameter(VisibilityProfile, profile);
            water.SetShaderParameter(VisibilityProfile, profile);
            _publishedVisibility = profile;
        }
        if (nativeKm == _publishedNativeFogKm) return;
        Clouds.SetShaderParameter(NativeFogKm, nativeKm);
        water.SetShaderParameter(NativeFogKm, nativeKm);
        _publishedNativeFogKm = nativeKm;
    }
}
