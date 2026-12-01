using Godot;
using System;

[Tool]
internal partial class MaritimeAerialPerspective : CompositorEffect
{
    internal readonly record struct Frame(Rid Environment, Rid Aerial, Vector3 Sun,
        float NativeFogLength, float BackgroundEnergy, float Skylight, bool Physical, Visibility Weather);
    internal readonly record struct Visibility(Vector4 Profile, float SeaLevelKm, Vector4 Front);

    private const string Atmosphere = "res://world/weather/atmosphere/";
    private const string VertexPath = "res://world/weather/cloud_rendering/cloud_resolve_vertex.gdshaderinc";
    private static readonly StringName SkyBuffers = "sky_buffers";
    private static readonly StringName FogBlack = "half_texture";
    private static readonly StringName FogWhite = "quarter_texture";
    private static readonly StringName ExtinctionProfile = "maritime_visibility_profile";
    private static readonly StringName SeaLevel = "maritime_sea_level_km";
    private static readonly StringName CloudWallFront = "cloud_wall_front";
    private readonly object _frameLock = new();
    private readonly AerialPerspectiveGpu[] _gpu = new AerialPerspectiveGpu[2];
    private readonly string _vertexSource, _fragmentSource;
    private readonly bool _resolveWithClouds;
    private Frame _frame;

    public MaritimeAerialPerspective() : this(resolveWithClouds: false) { }

    internal MaritimeAerialPerspective(bool resolveWithClouds)
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostSky;
        AccessResolvedDepth = true;
        AccessResolvedColor = !resolveWithClouds;
        _resolveWithClouds = resolveWithClouds;
        _vertexSource = Read(VertexPath);
        _fragmentSource = Read(Atmosphere + "opaque_aerial.gdshaderinc")
            .Replace(Include("optics"), Read(Atmosphere + "optics.gdshaderinc"), StringComparison.Ordinal)
            .Replace(Include("aerial_sampling"), Read(Atmosphere + "aerial_sampling.gdshaderinc"), StringComparison.Ordinal)
            .Replace(Include("maritime_visibility_math"), Read(Atmosphere + "maritime_visibility_math.gdshaderinc"), StringComparison.Ordinal);
    }

    internal void Publish(Godot.Environment environment, ShaderMaterial sky, bool active, float skylight = 1f) =>
        Publish(environment, sky, active, physical: true, skylight);

    internal void Publish(Godot.Environment environment, ShaderMaterial sky, bool active, bool physical, float skylight = 1f)
    {
        var frame = active ? Capture(environment, sky, physical, skylight) : default;
        lock (_frameLock) _frame = frame;
    }

    private static Frame Capture(Godot.Environment environment, ShaderMaterial sky, bool physical, float skylight)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(sky);
        if (sky.Shader == null) throw new InvalidOperationException("Opaque aerial perspective requires a sky shader.");
        if (!float.IsFinite(skylight) || skylight < 0f) throw new ArgumentOutOfRangeException(nameof(skylight));
        var weather = CaptureVisibility(sky, physical);
        if (!physical && weather.Profile.W == 0f) return default;
        var (nativeFogLength, energy) = CaptureFog(environment, sky);
        using var direction = sky.GetShaderParameter("solar_direction");
        var sun = direction.AsVector3();
        if (physical && (!sun.IsFinite() || !sun.IsNormalized()))
            throw new InvalidOperationException("Physical aerial perspective requires a unit solar direction.");
        return new Frame(environment.GetRid(), physical ? AerialLookup(sky) : default, sun,
            nativeFogLength, energy, skylight, physical, weather);
    }

    private static (float NativeFogLength, float BackgroundEnergy) CaptureFog(Godot.Environment environment, ShaderMaterial sky)
    {
        if (environment.BackgroundMode != Godot.Environment.BGMode.Sky)
            throw new InvalidOperationException("Opaque aerial perspective requires a sky background.");
        if (environment.FogEnabled && (environment.FogDensity != 0f || environment.FogSkyAffect != 0f))
            throw new InvalidOperationException("Opaque aerial perspective replaces ordinary environment fog.");
        if (environment.VolumetricFogEnabled && environment.VolumetricFogSkyAffect != 1f)
            throw new InvalidOperationException("Native volumetric fog must fully affect the sky probes.");
        if (!sky.GetShaderParameter("atmosphere_aerial_compositor").AsBool()
            || !sky.GetShaderParameter("compositor_clouds").AsBool())
            throw new InvalidOperationException("Enable both sky probes before publishing opaque air.");
        float energy = environment.BackgroundEnergyMultiplier;
        if (!(energy > 0f && float.IsFinite(energy)))
            throw new InvalidOperationException("Sky probes require a finite, nonzero background energy.");
        float reach = environment.VolumetricFogEnabled ? environment.VolumetricFogLength : 0f;
        if (!float.IsFinite(reach) || reach < 0f)
            throw new InvalidOperationException("Native volumetric fog requires a finite, nonnegative range.");
        return (reach, energy);
    }

    private static Visibility CaptureVisibility(ShaderMaterial sky, bool physical)
    {
        using var value = ShaderValue(sky, ExtinctionProfile);
        // Physical-only skies can still use their clear-air lookup without a weather profile.
        if (physical && value.VariantType == Variant.Type.Nil) return default;
        if (value.VariantType != Variant.Type.Vector4)
            throw new InvalidOperationException("Opaque aerial perspective requires a visibility profile.");
        var profile = value.AsVector4();
        if (!profile.IsFinite() || profile.X < 0f || profile.Y < 0f || profile.Z < 0f || profile.W < 0f)
            throw new InvalidOperationException("Visibility tint and extinction must be finite and nonnegative.");
        if (profile.W == 0f) return new(profile, 0f, default);
        using var level = ShaderValue(sky, SeaLevel);
        using var wall = ShaderValue(sky, CloudWallFront);
        float seaLevel = level.AsSingle();
        var front = wall.AsVector4();
        if (level.VariantType != Variant.Type.Float || !float.IsFinite(seaLevel))
            throw new InvalidOperationException("Weather visibility requires a finite sea level in kilometres.");
        if (wall.VariantType != Variant.Type.Vector4 || !front.IsFinite() || front.W is < 0f or > 1f
            || (front.W > 0f && !new Vector2(front.X, front.Y).IsNormalized()))
            throw new InvalidOperationException("Weather visibility requires a valid cloud wall plane and formation strength.");
        return new(profile, seaLevel, front);
    }

    private static Variant ShaderValue(ShaderMaterial sky, StringName name)
    {
        Variant value = sky.GetShaderParameter(name);
        return value.VariantType == Variant.Type.Nil ? RenderingServer.ShaderGetParameterDefault(sky.Shader.GetRid(), name) : value;
    }

    private static Rid AerialLookup(ShaderMaterial sky)
    {
        using var value = sky.GetShaderParameter("atmosphere_aerial");
        var texture = value.As<Texture2D>()
            ?? throw new InvalidOperationException("The aerial perspective lookup is missing.");
        Rid rid = texture.GetRid();
        return rid.IsValid ? rid : throw new InvalidOperationException("The aerial perspective lookup has no texture.");
    }

    public override void _RenderCallback(int effectCallbackType, RenderData data)
    {
        Frame frame;
        lock (_frameLock) frame = _frame;
        if (!frame.Environment.IsValid || frame.Environment != data.GetEnvironment()) return;
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        if (buffers.GetInternalSize() == Vector2I.Zero) return;
        if (!buffers.HasTexture(SkyBuffers, FogBlack) || !buffers.HasTexture(SkyBuffers, FogWhite))
            throw new InvalidOperationException("The sky did not produce both native fog probes.");
        using var scene = data.GetRenderSceneData();
        bool msaa = buffers.GetMsaa3D() != RenderingServer.ViewportMsaa.Disabled;
        int index = msaa ? 1 : 0;
        var renderer = _gpu[index] ??= new AerialPerspectiveGpu(_vertexSource, _fragmentSource, msaa);
        for (uint view = 0; view < buffers.GetViewCount(); view++)
            renderer.Draw(buffers, scene, view, frame, Probe(buffers, FogBlack, view), Probe(buffers, FogWhite, view),
                resolveColor: !_resolveWithClouds);
    }

    internal void ReleaseOnRenderThread()
    {
        lock (_frameLock) _frame = default;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            foreach (var renderer in _gpu) renderer?.Release();
            Array.Clear(_gpu);
        }));
    }

    private static Rid Probe(RenderSceneBuffersRD buffers, StringName channel, uint view) =>
        buffers.GetTextureSlice(SkyBuffers, channel, view, 0, 1, 1);

    private static string Read(string path) =>
        (GD.Load<ShaderInclude>(path) ?? throw new InvalidOperationException($"Missing shader source {path}.")).Code;

    private static string Include(string file) => $"#include \"{Atmosphere}{file}.gdshaderinc\"";
}
