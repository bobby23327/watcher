using Godot;
using System;

internal readonly record struct NavigationLightAtmosphere(float ExtinctionPerMetre, float Daylight, float HazeScatter);

public partial class MaritimeLight
{
    private static readonly StringName FarSeaEnabled = "maritime_far_sea_enabled";
    private static readonly StringName SeaLevelKm = "maritime_sea_level_km";
    private static readonly StringName VisibilityProfile = "maritime_visibility_profile";
    private static readonly StringName NativeFogKm = "maritime_native_fog_km";
    private const float ClearVisibilityKm = 10f;
    private const float SquallVisibilityKm = 4f;
    private const float VisibilityContrast = 0.1f;
    private const float KilometresPerMetre = 0.001f;
    private const float RainExtinctionReferenceRate = 28f;
    private const float RainExtinctionPerMetre = 0.00145f;
    private const float AnomalyFogExtinctionPerMetre = 0.00085f;
    private const float CloudWallFogExtinctionPerMetre = 0.00140f;
    private float? _voyageSeaLevelKm;
    private bool _voyageVisibility;
    private Vector4 _publishedVisibility;
    private float _publishedNativeFogKm = -1f;

    internal float NavigationLightFogPerMetre => _voyageVisibility
        ? _publishedVisibility.W * KilometresPerMetre
        : Environment.FogEnabled ? Environment.FogDensity : 0f;

    internal NavigationLightAtmosphere SampleNavigationLightAtmosphere(float rainRate, float anomalyBlend)
    {
        float baseExtinction = NavigationLightFogPerMetre;
        float rainExtinction = Mathf.Clamp(rainRate / RainExtinctionReferenceRate, 0f, 1.25f) * RainExtinctionPerMetre;
        float anomalyExtinction = Mathf.Clamp(anomalyBlend, 0f, 1f) * AnomalyFogExtinctionPerMetre;
        float wallExtinction = _wallFogProximity * CloudWallFogExtinctionPerMetre;
        float extinction = baseExtinction + rainExtinction + anomalyExtinction + wallExtinction;

        float solar = Mathf.SmoothStep(-0.10f, 0.24f, _lastSolarDirection.Y);
        float skyBrightness = Mathf.Clamp((Sun.LightEnergy * 0.45f + Environment.AmbientLightEnergy * 0.70f) / 1.35f, 0f, 1f);
        float daylight = solar * Mathf.Lerp(0.35f, 1f, skyBrightness);
        float haze = Mathf.Clamp((extinction - 0.00020f) / 0.00135f, 0.08f, 1f);
        return new(extinction, daylight, haze);
    }

    private void PublishVoyageSeaGeometry(ShaderMaterial water, float seaLevelKm)
    {
        ArgumentNullException.ThrowIfNull(water);
        if (!float.IsFinite(seaLevelKm)) throw new ArgumentOutOfRangeException(nameof(seaLevelKm));
        if (_voyageSeaLevelKm == seaLevelKm) return;
        if (!_voyageSeaLevelKm.HasValue)
        {
            CloudShaderSource.Set(Clouds, FarSeaEnabled, true);
            water.SetShaderParameter(FarSeaEnabled, true);
            _cloudRenderer?.Invalidate();
        }
        CloudShaderSource.Set(Clouds, SeaLevelKm, seaLevelKm);
        water.SetShaderParameter(SeaLevelKm, seaLevelKm);
        _voyageSeaLevelKm = seaLevelKm;
    }

    internal void PublishVoyageVisibility(ShaderMaterial water, float seaLevelKm, float squall)
    {
        PublishVoyageSeaGeometry(water, seaLevelKm);
        if (_cloudRenderer == null) return;
        if (!_voyageVisibility)
        {
            _voyageVisibility = true;
            UpdateAerialPerspective();
        }
        float opticalDepth = -Mathf.Log(VisibilityContrast);
        float extinction = opticalDepth * Mathf.Lerp(1f / ClearVisibilityKm, 1f / SquallVisibilityKm, squall);
        var tint = Environment.FogLightColor.SrgbToLinear() * Environment.FogLightEnergy;
        var profile = new Vector4(tint.R, tint.G, tint.B, extinction);
        float nativeKm = Environment.VolumetricFogEnabled ? Environment.VolumetricFogLength * KilometresPerMetre : 0f;
        PublishVisibilityUniforms(water, profile, nativeKm);
    }

    private void PublishVisibilityUniforms(ShaderMaterial water, Vector4 profile, float nativeKm)
    {
        if (profile != _publishedVisibility)
        {
            CloudShaderSource.Set(Clouds, VisibilityProfile, profile);
            water.SetShaderParameter(VisibilityProfile, profile);
            _publishedVisibility = profile;
        }
        if (nativeKm == _publishedNativeFogKm) return;
        CloudShaderSource.Set(Clouds, NativeFogKm, nativeKm);
        water.SetShaderParameter(NativeFogKm, nativeKm);
        _publishedNativeFogKm = nativeKm;
    }
}
