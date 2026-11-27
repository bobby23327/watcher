using Godot;
using System;

[Tool]
internal partial class MaritimeAerialPerspective : CompositorEffect
{
    internal readonly record struct Frame(Rid Environment, Rid Aerial, Vector3 Sun,
        float NativeFogLength, float BackgroundEnergy, float Skylight = 1f);

    private const string Atmosphere = "res://world/weather/atmosphere/";
    private const string VertexPath = "res://world/weather/cloud_rendering/cloud_resolve_vertex.gdshaderinc";
    private static readonly StringName SkyBuffers = "sky_buffers";
    private static readonly StringName FogBlack = "half_texture";
    private static readonly StringName FogWhite = "quarter_texture";
    private readonly object _frameLock = new();
    private readonly AerialPerspectiveGpu[] _gpu = new AerialPerspectiveGpu[2];
    private readonly string _vertexSource, _fragmentSource;
    private Frame _frame;

    public MaritimeAerialPerspective()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostSky;
        AccessResolvedDepth = true;
        AccessResolvedColor = true;
        _vertexSource = Read(VertexPath);
        _fragmentSource = Read(Atmosphere + "opaque_aerial.gdshaderinc")
            .Replace(Include("optics"), Read(Atmosphere + "optics.gdshaderinc"), StringComparison.Ordinal)
            .Replace(Include("aerial_sampling"), Read(Atmosphere + "aerial_sampling.gdshaderinc"), StringComparison.Ordinal);
    }

    internal void Publish(Godot.Environment environment, ShaderMaterial sky, bool active, float skylight = 1f)
    {
        var frame = active ? Capture(environment, sky, skylight) : default;
        lock (_frameLock) _frame = frame;
    }

    private static Frame Capture(Godot.Environment environment, ShaderMaterial sky, float skylight)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(sky);
        if (environment.BackgroundMode != Godot.Environment.BGMode.Sky)
            throw new InvalidOperationException("Opaque aerial perspective requires a sky background.");
        if (environment.FogEnabled && (environment.FogDensity > 0f || environment.FogSkyAffect > 0f))
            throw new InvalidOperationException("Opaque aerial perspective replaces ordinary environment fog.");
        if (environment.VolumetricFogEnabled && environment.VolumetricFogSkyAffect != 1f)
            throw new InvalidOperationException("Native volumetric fog must fully affect the sky probes.");
        if (!sky.GetShaderParameter("atmosphere_aerial_compositor").AsBool()
            || !sky.GetShaderParameter("compositor_clouds").AsBool())
            throw new InvalidOperationException("Enable both sky probes before publishing opaque air.");
        float energy = environment.BackgroundEnergyMultiplier;
        if (!(energy > 0f && float.IsFinite(energy)))
            throw new InvalidOperationException("Sky probes require a finite, nonzero background energy.");
        var texture = sky.GetShaderParameter("atmosphere_aerial").As<Texture2D>()
            ?? throw new InvalidOperationException("The aerial perspective lookup is missing.");
        var sun = sky.GetShaderParameter("solar_direction").AsVector3();
        if (!sun.IsFinite() || !sun.IsNormalized())
            throw new InvalidOperationException("Opaque aerial perspective requires a unit solar direction.");
        return new Frame(environment.GetRid(), texture.GetRid(), sun,
            environment.VolumetricFogEnabled ? environment.VolumetricFogLength : 0f, energy, skylight);
    }

    public override void _RenderCallback(int effectCallbackType, RenderData data)
    {
        Frame frame;
        lock (_frameLock) frame = _frame;
        if (!frame.Environment.IsValid || frame.Environment != data.GetEnvironment()) return;
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        if (buffers.GetInternalSize() == Vector2I.Zero) return;
        if (!buffers.HasTexture(SkyBuffers, FogBlack) || !buffers.HasTexture(SkyBuffers, FogWhite))
            throw new InvalidOperationException("The physical sky did not produce both fog probes.");
        using var scene = data.GetRenderSceneData();
        bool msaa = buffers.GetMsaa3D() != RenderingServer.ViewportMsaa.Disabled;
        int index = msaa ? 1 : 0;
        var renderer = _gpu[index] ??= new AerialPerspectiveGpu(_vertexSource, _fragmentSource, msaa);
        for (uint view = 0; view < buffers.GetViewCount(); view++)
            renderer.Draw(buffers, scene, view, frame, Probe(buffers, FogBlack, view), Probe(buffers, FogWhite, view));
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
