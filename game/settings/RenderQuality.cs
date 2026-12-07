using Godot;
using System;
using System.IO;
using ShadowFilter = Godot.RenderingServer.ShadowQuality;
using OcclusionQuality = Godot.RenderingServer.EnvironmentSsaoQuality;
using SolarShadowMode = MaritimeLight.SolarShadowMode;

internal enum RenderQualityPreset { Performance, Balanced, Quality, Custom }

internal readonly record struct RenderQuality(
    float Scale, Viewport.Msaa Msaa, ShadowFilter SunShadows, OcclusionQuality Occlusion, Vector2I Fog,
    Surf.SprayResolution ShoreSpray, LighthouseBeacon.BeamQuality Offshore,
    SolarShadowMode SunShadowMode = SolarShadowMode.Authored)
{
    private const string Section = "quality";
    private const string ShoreSprayKey = "shore_spray_resolution";
    private const string SunShadowModeKey = "sun_shadow_mode";
    private const string SunShadowFilterKey = "sun_shadow_filter";
    internal const ShadowFilter FixedRadiusFilter = ShadowFilter.SoftHigh;
    private const string SsaoSettings = "rendering/environment/ssao/";
    private const string FogSettings = "rendering/environment/volumetric_fog/";
    private const float MinRenderScale = 0.1f, MaxRenderScale = 2f;
    private const int MinFogDimension = 16, MaxFogDimension = 512;
    private const float PerformanceScale = 0.75f, BalancedScale = 0.85f, NativeScale = 1f;
    private static readonly Vector2I PerformanceFog = new(32, 32), BalancedFog = new(64, 64);
    private static readonly ShadowFilter AuthoredSun =
        (ShadowFilter)(int)Setting("rendering/lights_and_shadows/directional_shadow/soft_shadow_filter_quality");
    private static readonly OcclusionQuality AuthoredOcclusion = (OcclusionQuality)(int)Setting(SsaoSettings + "quality");
    private static readonly Vector2I AuthoredFog = new((int)Setting(FogSettings + "volume_size"), (int)Setting(FogSettings + "volume_depth"));

    // RenderingServer exposes setters only for these process-wide quality levels.
    private static ShadowFilter _sun = AuthoredSun;
    private static OcclusionQuality _occlusion = AuthoredOcclusion;
    private static Vector2I _fog = AuthoredFog;

    internal static RenderQuality Authored { get; } =
        new(NativeScale, (Viewport.Msaa)(int)Setting("rendering/anti_aliasing/quality/msaa_3d"),
            AuthoredSun, AuthoredOcclusion, AuthoredFog, Surf.SprayResolution.Full, LighthouseBeacon.BeamQuality.High);

    internal static RenderQuality Current(Viewport view, Surf surf, LighthouseSignal beacon, MaritimeLight lighting = null) =>
        new(view.Scaling3DScale, view.Msaa3D, _sun, _occlusion, _fog, surf.Resolution, beacon.Quality,
            lighting?.SunShadowMode ?? SolarShadowMode.Authored);

    internal RenderQuality WithPreset(RenderQualityPreset preset) => preset switch
    {
        RenderQualityPreset.Performance => this with { Scale = PerformanceScale, Msaa = Viewport.Msaa.Disabled,
            SunShadows = ShadowFilter.SoftLow, Fog = PerformanceFog, ShoreSpray = Surf.SprayResolution.Half },
        RenderQualityPreset.Balanced => this with { Scale = BalancedScale, Msaa = Viewport.Msaa.Msaa2X,
            Fog = BalancedFog, ShoreSpray = Surf.SprayResolution.Half },
        RenderQualityPreset.Quality => this with { Scale = NativeScale },
        _ => throw new System.ArgumentOutOfRangeException(nameof(preset)),
    };

    internal RenderQuality Read(ConfigFile state)
    {
        var quality = new RenderQuality(
            (float)ReadValue(state, "render_scale", Scale),
            (Viewport.Msaa)(long)ReadValue(state, "msaa", (int)Msaa),
            ReadSunShadowFilter(state),
            (OcclusionQuality)(long)ReadValue(state, "ssao_quality", (int)Occlusion),
            (Vector2I)ReadValue(state, "fog_volume", Fog),
            ReadShoreSpray(state), (LighthouseBeacon.BeamQuality)(long)ReadValue(state, "offshore_beam", (int)Offshore),
            ReadSunShadowMode(state));
        if (!Enum.IsDefined(quality.Offshore))
            throw new InvalidDataException($"Unsupported offshore beam quality: {quality.Offshore}.");
        if (!float.IsFinite(quality.Scale) || quality.Scale < MinRenderScale || quality.Scale > MaxRenderScale)
            throw new InvalidDataException($"3D render scale outside [{MinRenderScale}, {MaxRenderScale}]: {quality.Scale}");
        if (quality.Msaa is < Viewport.Msaa.Disabled or >= Viewport.Msaa.Max)
            throw new InvalidDataException($"Unsupported MSAA level: {quality.Msaa}");
        if (quality.Occlusion is < OcclusionQuality.VeryLow or > OcclusionQuality.Ultra)
            throw new InvalidDataException($"Unsupported SSAO quality: {quality.Occlusion}");
        if (quality.Fog.X is < MinFogDimension or > MaxFogDimension || quality.Fog.Y is < MinFogDimension or > MaxFogDimension)
            throw new InvalidDataException($"Unsupported volumetric fog grid: {quality.Fog}");
        return quality;
    }

    private ShadowFilter ReadSunShadowFilter(ConfigFile state)
    {
        long value = (long)ReadValue(state, SunShadowFilterKey, (int)SunShadows);
        if (value is < (long)ShadowFilter.Hard or >= (long)ShadowFilter.Max)
            throw new InvalidDataException($"Unsupported sun shadow filter: {value}.");
        return (ShadowFilter)value;
    }

    private static SolarShadowMode ReadSunShadowMode(ConfigFile state)
    {
        long value = (long)ReadValue(state, SunShadowModeKey, (int)SolarShadowMode.Authored);
        return value switch
        {
            (long)SolarShadowMode.Authored => SolarShadowMode.Authored,
            (long)SolarShadowMode.FixedRadius => SolarShadowMode.FixedRadius,
            _ => throw new InvalidDataException($"Unsupported sun shadow mode: {value}.")
        };
    }

    private static Surf.SprayResolution ReadShoreSpray(ConfigFile state)
    {
        long value = (long)ReadValue(state, ShoreSprayKey, (int)Surf.SprayResolution.Full);
        return value switch
        {
            (int)Surf.SprayResolution.Full => Surf.SprayResolution.Full,
            (int)Surf.SprayResolution.Half => Surf.SprayResolution.Half,
            _ => throw new InvalidDataException($"Unsupported shore spray resolution: {value}.")
        };
    }

    private static Variant ReadValue(ConfigFile state, string key, Variant fallback)
    {
        var value = state.GetValue(Section, key, fallback);
        if (value.VariantType != fallback.VariantType)
            throw new InvalidDataException($"Expected {fallback.VariantType} at {Section}/{key}, found {value.VariantType}.");
        return value;
    }

    internal void Write(ConfigFile state)
    {
        state.SetValue(Section, "render_scale", Scale);
        state.SetValue(Section, "msaa", (int)Msaa);
        state.SetValue(Section, SunShadowFilterKey, (int)SunShadows);
        state.SetValue(Section, SunShadowModeKey, (int)SunShadowMode);
        state.SetValue(Section, "ssao_quality", (int)Occlusion);
        state.SetValue(Section, "fog_volume", Fog);
        state.SetValue(Section, ShoreSprayKey, (int)ShoreSpray);
        state.SetValue(Section, "offshore_beam", (int)Offshore);
    }

    internal void Apply(Viewport view, Surf surf, LighthouseSignal beacon, MaritimeLight lighting = null)
    {
        var filter = SunShadowMode switch
        {
            SolarShadowMode.Authored => SunShadows,
            SolarShadowMode.FixedRadius when lighting != null => FixedRadiusFilter,
            SolarShadowMode.FixedRadius => throw new InvalidOperationException("Fixed radius shadows require a station sun."),
            _ => throw new ArgumentOutOfRangeException(nameof(SunShadowMode), SunShadowMode, null)
        };
        lighting?.SetSolarShadowMode(SunShadowMode);
        if (view.Scaling3DScale != Scale) view.Scaling3DScale = Scale;
        if (view.Msaa3D != Msaa) view.Msaa3D = Msaa;
        if (_sun != filter) RenderingServer.DirectionalSoftShadowFilterSetQuality(filter);
        if (_occlusion != Occlusion) ApplyOcclusion(Occlusion);
        if (_fog != Fog) RenderingServer.EnvironmentSetVolumetricFogVolumeSize(Fog.X, Fog.Y);
        (_sun, _occlusion, _fog) = (filter, Occlusion, Fog);
        if (surf.Resolution != ShoreSpray) surf.Resolution = ShoreSpray;
        beacon.Quality = Offshore;
    }

    private static Variant Setting(string path) => ProjectSettings.GetSettingWithOverride(path);

    private static void ApplyOcclusion(OcclusionQuality quality) =>
        RenderingServer.EnvironmentSetSsaoQuality(quality, (bool)Setting(SsaoSettings + "half_size"),
            (float)Setting(SsaoSettings + "adaptive_target"), (int)Setting(SsaoSettings + "blur_passes"),
            (float)Setting(SsaoSettings + "fadeout_from"), (float)Setting(SsaoSettings + "fadeout_to"));
}
