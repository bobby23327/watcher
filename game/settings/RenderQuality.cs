using Godot;
using System.IO;
using ShadowFilter = Godot.RenderingServer.ShadowQuality;
using OcclusionQuality = Godot.RenderingServer.EnvironmentSsaoQuality;

internal enum RenderQualityPreset { Performance, Balanced, Quality, Custom }

internal readonly record struct RenderQuality(
    float Scale, Viewport.Msaa Msaa, ShadowFilter SunShadows, OcclusionQuality Occlusion, Vector2I Fog,
    Surf.SprayResolution ShoreSpray, LighthouseBeacon.BeamQuality Offshore)
{
    private const string Section = "quality";
    private const string ShoreSprayKey = "shore_spray_resolution";
    private const string SsaoSettings = "rendering/environment/ssao/";
    private const string FogSettings = "rendering/environment/volumetric_fog/";
    private const float MinRenderScale = 0.1f, MaxRenderScale = 2f;
    private const int MinFogDimension = 16, MaxFogDimension = 512;
    private const float PerformanceScale = 0.75f, BalancedScale = 0.85f, NativeScale = 1f;
    private static readonly Vector2I PerformanceFog = new(32, 32), BalancedFog = new(64, 64);
    // RenderingServer exposes setters only for these process-wide quality levels.
    private static ShadowFilter _sun = (ShadowFilter)(int)Setting("rendering/lights_and_shadows/directional_shadow/soft_shadow_filter_quality");
    private static OcclusionQuality _occlusion = (OcclusionQuality)(int)Setting(SsaoSettings + "quality");
    private static Vector2I _fog = new((int)Setting(FogSettings + "volume_size"), (int)Setting(FogSettings + "volume_depth"));

    internal static RenderQuality Current(Viewport view, Surf surf, LighthouseSignal beacon) =>
        new(view.Scaling3DScale, view.Msaa3D, _sun, _occlusion, _fog, surf.Resolution, beacon.Quality);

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
            (ShadowFilter)(long)ReadValue(state, "sun_shadow_filter", (int)SunShadows),
            (OcclusionQuality)(long)ReadValue(state, "ssao_quality", (int)Occlusion),
            (Vector2I)ReadValue(state, "fog_volume", Fog),
            ReadShoreSpray(state), (LighthouseBeacon.BeamQuality)(long)ReadValue(state, "offshore_beam", (int)Offshore));
        if (!System.Enum.IsDefined(quality.Offshore))
            throw new InvalidDataException($"Unsupported offshore beam quality: {quality.Offshore}.");
        if (!float.IsFinite(quality.Scale) || quality.Scale < MinRenderScale || quality.Scale > MaxRenderScale)
            throw new InvalidDataException($"3D render scale outside [{MinRenderScale}, {MaxRenderScale}]: {quality.Scale}");
        if (quality.Msaa is < Viewport.Msaa.Disabled or >= Viewport.Msaa.Max)
            throw new InvalidDataException($"Unsupported MSAA level: {quality.Msaa}");
        if (quality.SunShadows is < ShadowFilter.Hard or >= ShadowFilter.Max)
            throw new InvalidDataException($"Unsupported sun shadow filter: {quality.SunShadows}");
        if (quality.Occlusion is < OcclusionQuality.VeryLow or > OcclusionQuality.Ultra)
            throw new InvalidDataException($"Unsupported SSAO quality: {quality.Occlusion}");
        if (quality.Fog.X is < MinFogDimension or > MaxFogDimension || quality.Fog.Y is < MinFogDimension or > MaxFogDimension)
            throw new InvalidDataException($"Unsupported volumetric fog grid: {quality.Fog}");
        return quality;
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
        state.SetValue(Section, "sun_shadow_filter", (int)SunShadows);
        state.SetValue(Section, "ssao_quality", (int)Occlusion);
        state.SetValue(Section, "fog_volume", Fog);
        state.SetValue(Section, ShoreSprayKey, (int)ShoreSpray);
        state.SetValue(Section, "offshore_beam", (int)Offshore);
    }

    internal void Apply(Viewport view, Surf surf, LighthouseSignal beacon)
    {
        if (view.Scaling3DScale != Scale) view.Scaling3DScale = Scale;
        if (view.Msaa3D != Msaa) view.Msaa3D = Msaa;
        if (_sun != SunShadows) RenderingServer.DirectionalSoftShadowFilterSetQuality(SunShadows);
        if (_occlusion != Occlusion) ApplyOcclusion(Occlusion);
        if (_fog != Fog) RenderingServer.EnvironmentSetVolumetricFogVolumeSize(Fog.X, Fog.Y);
        (_sun, _occlusion, _fog) = (SunShadows, Occlusion, Fog);
        if (surf.Resolution != ShoreSpray) surf.Resolution = ShoreSpray;
        beacon.Quality = Offshore;
    }

    private static Variant Setting(string path) => ProjectSettings.GetSettingWithOverride(path);

    private static void ApplyOcclusion(OcclusionQuality quality) =>
        RenderingServer.EnvironmentSetSsaoQuality(quality, (bool)Setting(SsaoSettings + "half_size"),
            (float)Setting(SsaoSettings + "adaptive_target"), (int)Setting(SsaoSettings + "blur_passes"),
            (float)Setting(SsaoSettings + "fadeout_from"), (float)Setting(SsaoSettings + "fadeout_to"));
}
