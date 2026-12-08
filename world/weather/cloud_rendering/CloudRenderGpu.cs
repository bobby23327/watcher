using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class CloudRenderGpu
{
    private const int GroupSide = 8;
    internal const string TraceStart = "watcher.cloud.trace.";
    internal const string DepthEnd = "watcher.cloud.depth-end";
    internal const string TraceEnd = "watcher.cloud.trace-end";
    internal const string AuroraEnd = "watcher.cloud.aurora-end";
    internal const string CompositeEnd = "watcher.cloud.composite-end";
    internal const string MsaaEnd = "watcher.cloud.msaa-end";
    private static readonly StringName Context = "watcher_clouds";
    private static readonly StringName AuroraContext = "watcher_aurora";
    private static readonly StringName SkyBuffers = "sky_buffers";
    private static readonly StringName FogOverBlack = "half_texture";
    private static readonly StringName FogOverWhite = "quarter_texture";
    private const RenderingDevice.TextureUsageBits HistoryUsage =
        RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit;
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice()
        ?? throw new NotSupportedException("Volumetric clouds require a RenderingDevice.");
    private readonly Dictionary<long, Rid> _drawPipelines = new();
    private readonly record struct HistoryTextures(Rid Color, Rid Geometry, Rid Shafts, Rid Discharge);
    internal readonly record struct ViewTarget(Rid ResolveShader, Rid Color, Rid Depth, Rid ResolvedColor, Rid FogBlack, Rid FogWhite, Rid BlueNoise,
        Vector2I FullSize, Vector2I Size, uint Layer, bool Reflection, bool AuroraActive);
    internal readonly record struct ViewPass(ViewTarget Target, Rid Depth, Rid Trace, Rid Aurora, Rid Resolve, Rid Framebuffer, Rid Pipeline);
    private readonly Rid _resolve, _camera;
    private readonly CloudComputePrograms _compute;
    private readonly bool _ownsCompute;
    private readonly Rid _nearest, _linear, _repeat, _mipRepeat;
    private readonly Rid[] _weatherSamplers;
    private readonly Rid[] _boundWeatherTextures;
    private readonly int _blueNoiseIndex;
    private Rid _weatherSet;
    private readonly bool _msaa, _compactHistory;

    internal CloudRenderGpu(CloudShaderSource source, CloudShaderPrograms programs, bool msaa, int cameraFloats, int weatherFloats,
        CloudComputePrograms compute = null)
    {
        _msaa = msaa;
        _compactHistory = SupportsCompactHistory(_device);
        _ownsCompute = compute == null;
        _compute = compute ?? new(_device, programs, _compactHistory, weatherFloats);
        bool initialized = false;
        try
        {
            _ = _compute.Trace;
            var version = CloudShaderPrograms.Version(trace: false, msaa, _compactHistory);
            if (CloudStartupWarmup.TryTakeResolve(version, programs.Fingerprint, out var prepared))
            {
                _resolve = prepared.Resources.Shader;
                _drawPipelines.Add(prepared.Format, prepared.Resources.Pipeline);
                CloudPipelineTiming.End(version, CloudPipelinePhase.Callback, "resolve_reused", CloudPipelineTiming.Start());
            }
            else _resolve = programs.CreateShader(_device, version, CloudPipelinePhase.Callback);
            _camera = Require(_device.UniformBufferCreate((uint)(sizeof(float) * cameraFloats)), "camera buffer");
            _nearest = Sampler(false, false, false);
            _linear = Sampler(true, false, false);
            _repeat = Sampler(true, true, false);
            _mipRepeat = Sampler(true, true, true);
            _weatherSamplers = WeatherSamplers(source);
            _blueNoiseIndex = FindTextureIndex(source, "cloud_blue_noise");
            _boundWeatherTextures = new Rid[source.TextureCount];
            initialized = true;
        }
        finally { if (!initialized) Release(); }
    }

    private static int FindTextureIndex(CloudShaderSource source, string name)
    {
        for (int i = 0; i < source.TextureCount; i++)
            if (source.TextureName(i) == name) return i;
        throw new InvalidOperationException($"Missing required cloud texture binding {name}.");
    }

    private Rid Sampler(bool linear, bool repeat, bool mips)
    {
        var mode = repeat ? RenderingDevice.SamplerRepeatMode.Repeat : RenderingDevice.SamplerRepeatMode.ClampToEdge;
        var filter = linear ? RenderingDevice.SamplerFilter.Linear : RenderingDevice.SamplerFilter.Nearest;
        using var state = new RDSamplerState { MinFilter = filter, MagFilter = filter,
            MipFilter = mips ? RenderingDevice.SamplerFilter.Linear : RenderingDevice.SamplerFilter.Nearest,
            RepeatU = mode, RepeatV = mode, RepeatW = mode };
        return Require(_device.SamplerCreate(state), "sampler");
    }

    internal static bool SupportsCompactHistory(RenderingDevice device) =>
        device.TextureIsFormatSupportedForUsage(RenderingDevice.DataFormat.R32Uint, HistoryUsage) &&
        device.TextureIsFormatSupportedForUsage(RenderingDevice.DataFormat.R16Sfloat, HistoryUsage);

    private HistoryTextures Textures(RenderSceneBuffersRD buffers, Vector2I size, uint view, int index, bool reflection)
    {
        const RenderingDevice.DataFormat Rgba = RenderingDevice.DataFormat.R16G16B16A16Sfloat;
        var color = Texture(buffers, $"color_{view}_{index}", size, Rgba);
        var geometry = Texture(buffers, $"geometry_{view}_{index}", size,
            _compactHistory ? RenderingDevice.DataFormat.R32Uint : Rgba);
        Rid shafts = default;
        if (_compactHistory)
        {
            // Reflection cameras never integrate low-altitude sun shafts.
            string name = reflection ? $"unused_shafts_{index}" : $"shafts_{view}_{index}";
            shafts = Texture(buffers, name, reflection ? Vector2I.One : size, RenderingDevice.DataFormat.R16Sfloat);
        }
        // Discharge light lives for one frame, so both history buffers share it.
        return new(color, geometry, shafts, Texture(buffers, $"discharge_{view}", size, Rgba));
    }

    private static Rid Texture(RenderSceneBuffersRD buffers, string name, Vector2I size, RenderingDevice.DataFormat format) =>
        Texture(buffers, Context, name, size, format);

    private static Rid Texture(RenderSceneBuffersRD buffers, StringName context, StringName name,
        Vector2I size, RenderingDevice.DataFormat format) =>
        buffers.HasTexture(context, name) ? buffers.GetTexture(context, name) :
            Require(buffers.CreateTexture(context, name, format, (uint)HistoryUsage,
                RenderingDevice.TextureSamples.Samples1, size, 1, 1, false, false), name);

    internal void UploadWeather(float[] values, long publication) => _compute.UploadWeather(values, publication);

    internal bool Draw(RenderSceneBuffersRD buffers, uint view, Vector2I fullSize, Vector2I size, ReadOnlySpan<float> camera,
        Rid[] weatherTextures, bool reflection, bool auroraActive, int outputIndex, CloudRenderEffect.HistoryReset reset,
        bool timing, ref ViewPass pass)
    {
        var inputs = new ViewTarget(_resolve, buffers.GetColorLayer(view, _msaa), buffers.GetDepthLayer(view, _msaa),
            buffers.GetColorLayer(view, false), SkyLayer(buffers, FogOverBlack, view), SkyLayer(buffers, FogOverWhite, view),
            auroraActive ? weatherTextures[_blueNoiseIndex] : default, fullSize, size, view, reflection, auroraActive);
        if (!inputs.Color.IsValid || !inputs.Depth.IsValid || !inputs.ResolvedColor.IsValid ||
            !inputs.FogBlack.IsValid || !inputs.FogWhite.IsValid) return false;
        Upload(_camera, camera);
        if (inputs != pass.Target || !PassIsValid(pass))
            pass = PrepareView(buffers, inputs, outputIndex);
        Rid textures = TextureSet(weatherTextures);
        if (timing) _device.CaptureTimestamp(TraceStart + reset);
        if (_msaa) PrepareDepth(size, pass.Depth, auroraActive);
        if (timing) _device.CaptureTimestamp(DepthEnd);
        Trace(size, textures, pass.Trace);
        if (timing) _device.CaptureTimestamp(TraceEnd);
        if (auroraActive)
        {
            TraceAurora(fullSize, pass.Aurora);
            if (timing) _device.CaptureTimestamp(AuroraEnd);
        }
        Resolve(pass);
        if (timing) _device.CaptureTimestamp(CompositeEnd);
        if (_msaa) Check(_device.TextureResolveMultisample(inputs.Color, inputs.ResolvedColor), "MSAA color resolve");
        if (timing) _device.CaptureTimestamp(MsaaEnd);
        return true;
    }

    private static Rid SkyLayer(RenderSceneBuffersRD buffers, StringName name, uint view) =>
        buffers.GetTextureSlice(SkyBuffers, name, view, 0, 1, 1);

    internal static bool HasSkyPass(RenderSceneBuffersRD buffers) =>
        buffers.HasTexture(SkyBuffers, FogOverBlack) && buffers.HasTexture(SkyBuffers, FogOverWhite);

    private bool PassIsValid(in ViewPass pass) =>
        _device.UniformSetIsValid(pass.Trace) && (!_msaa || _device.UniformSetIsValid(pass.Depth))
        && (!pass.Target.AuroraActive || _device.UniformSetIsValid(pass.Aurora))
        && _device.UniformSetIsValid(pass.Resolve) && _device.FramebufferIsValid(pass.Framebuffer);

    private ViewPass PrepareView(RenderSceneBuffersRD buffers, ViewTarget target, int outputIndex)
    {
        var earlier = Textures(buffers, target.Size, target.Layer, 1 - outputIndex, target.Reflection);
        var later = Textures(buffers, target.Size, target.Layer, outputIndex, target.Reflection);
        var depth = DepthInputs(buffers, target);
        Rid laterAurora = AuroraTexture(buffers, target, outputIndex);
        Rid auroraSet = target.AuroraActive ? AuroraBindings(depth.Aurora, later.Color,
            RenderingServer.TextureGetRdTexture(target.BlueNoise), AuroraTexture(buffers, target, 1 - outputIndex), laterAurora) : default;
        var framebuffer = Require(FramebufferCacheRD.GetCacheMultipass([target.Color], [], 1), "color framebuffer");
        return new(target, depth.Set, TraceBindings(depth.Cloud, earlier, later), auroraSet,
            ResolveBindings(target, later, laterAurora), framebuffer, ResolvePipeline(framebuffer, target.Color));
    }

    internal static void ReleaseAurora(RenderSceneBuffersRD buffers) => buffers.ClearContext(AuroraContext);

    internal static void ReleaseClouds(RenderSceneBuffersRD buffers) => buffers.ClearContext(Context);

    private static Rid AuroraTexture(RenderSceneBuffersRD buffers, ViewTarget target, int index) => target.AuroraActive
        ? Texture(buffers, AuroraContext, $"history_{target.Layer}_{index}", target.FullSize, RenderingDevice.DataFormat.R16G16B16A16Sfloat)
        : Texture(buffers, "unused_aurora", Vector2I.One, RenderingDevice.DataFormat.R16G16B16A16Sfloat);

    private (Rid Cloud, Rid Aurora, Rid Set) DepthInputs(RenderSceneBuffersRD buffers, ViewTarget target)
    {
        if (!_msaa) return (target.Depth, target.Depth, default);
        const RenderingDevice.DataFormat R32 = RenderingDevice.DataFormat.R32Sfloat;
        Rid cloud = Texture(buffers, $"trace_depth_{target.Layer}", target.Size, R32);
        Rid aurora = target.AuroraActive ? Texture(buffers, AuroraContext, $"opaque_coverage_{target.Layer}", target.Size, R32)
            : Texture(buffers, "unused_aurora_depth", Vector2I.One, R32);
        Rid set = CachedSet(_compute.Depth.Shader, 0, [Sampled(0, _nearest, target.Depth),
            Bind(1, RenderingDevice.UniformType.Image, cloud), Bind(2, RenderingDevice.UniformType.Image, aurora)]);
        return (cloud, aurora, set);
    }

    private void PrepareDepth(Vector2I size, Rid uniforms, bool auroraActive)
    {
        Span<uint> constants = stackalloc uint[1] { auroraActive ? 1u : 0u };
        Dispatch(_compute.Depth.Pipeline, size, uniforms, MemoryMarshal.AsBytes(constants));
    }

    private Rid AuroraBindings(Rid depth, Rid cloudColor, Rid blueNoise, Rid historyAurora, Rid output)
    {
        Godot.Collections.Array<RDUniform> bindings =
            [Buffer(0, _camera), Buffer(1, _compute.Weather), Sampled(2, _nearest, depth),
             Sampled(3, _nearest, cloudColor), Sampled(4, _nearest, blueNoise),
             Bind(5, RenderingDevice.UniformType.Image, output), Sampled(6, _linear, historyAurora)];
        return CachedSet(_compute.Aurora.Shader, 0, bindings);
    }

    private void TraceAurora(Vector2I size, Rid uniforms) => Dispatch(_compute.Aurora.Pipeline, size, uniforms);

    private void Dispatch(Rid pipeline, Vector2I size, Rid uniforms, ReadOnlySpan<byte> constants = default)
    {
        var groups = (size + Vector2I.One * (GroupSide - 1)) / GroupSide;
        long compute = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(compute, pipeline);
        _device.ComputeListBindUniformSet(compute, uniforms, 0);
        if (!constants.IsEmpty) _device.ComputeListSetPushConstant(compute, constants, (uint)constants.Length);
        _device.ComputeListDispatch(compute, (uint)groups.X, (uint)groups.Y, 1);
        _device.ComputeListEnd();
    }

    private Rid TraceBindings(Rid depth, HistoryTextures earlier, HistoryTextures later)
    {
        Godot.Collections.Array<RDUniform> bindings =
            [Buffer(0, _camera), Buffer(1, _compute.Weather), Sampled(2, _nearest, depth),
             Sampled(3, _nearest, earlier.Color), Sampled(4, _nearest, earlier.Geometry),
             Bind(5, RenderingDevice.UniformType.Image, later.Color), Bind(6, RenderingDevice.UniformType.Image, later.Geometry),
             Bind(9, RenderingDevice.UniformType.Image, later.Discharge)];
        if (_compactHistory)
        {
            bindings.Add(Sampled(7, _nearest, earlier.Shafts));
            bindings.Add(Bind(8, RenderingDevice.UniformType.Image, later.Shafts));
        }
        return CachedSet(_compute.Trace.Shader, 0, bindings);
    }

    private void Trace(Vector2I size, Rid weatherTextures, Rid uniforms)
    {
        var groups = (size + Vector2I.One * (GroupSide - 1)) / GroupSide;
        long compute = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(compute, _compute.Trace.Pipeline);
        _device.ComputeListBindUniformSet(compute, uniforms, 0);
        _device.ComputeListBindUniformSet(compute, weatherTextures, 1);
        _device.ComputeListDispatch(compute, (uint)groups.X, (uint)groups.Y, 1);
        _device.ComputeListEnd();
    }

    private Rid ResolveBindings(ViewTarget target, HistoryTextures output, Rid auroraTexture)
    {
        Godot.Collections.Array<RDUniform> bindings = [Buffer(0, _camera), Sampled(2, _nearest, target.Depth),
            Sampled(3, _nearest, output.Color), Sampled(4, _nearest, output.Geometry),
            Sampled(5, _linear, target.FogBlack), Sampled(6, _linear, target.FogWhite),
            Sampled(9, _nearest, output.Discharge), Sampled(10, _linear, auroraTexture)];
        if (_compactHistory) bindings.Add(Sampled(7, _nearest, output.Shafts));
        return CachedSet(_resolve, 0, bindings);
    }

    private void Resolve(in ViewPass pass)
    {
        long draw = _device.DrawListBegin(pass.Framebuffer, RenderingDevice.DrawFlags.DefaultAll);
        _device.DrawListBindRenderPipeline(draw, pass.Pipeline);
        _device.DrawListBindUniformSet(draw, pass.Resolve, 0);
        _device.DrawListDraw(draw, false, 1, 3);
        _device.DrawListEnd();
    }

    private Rid ResolvePipeline(Rid framebuffer, Rid target)
    {
        long format = _device.FramebufferGetFormat(framebuffer);
        if (_drawPipelines.TryGetValue(format, out var pipeline)) return pipeline;
        var version = CloudShaderPrograms.Version(trace: false, _msaa, _compactHistory);
        pipeline = CreateResolvePipeline(_device, _resolve, target, format, version, CloudPipelinePhase.Callback);
        _drawPipelines.Add(format, pipeline);
        return pipeline;
    }

    internal static long ColorFramebufferFormat(RenderingDevice device, Rid target) =>
        device.FramebufferGetFormat(Require(FramebufferCacheRD.GetCacheMultipass([target], [], 1), "color framebuffer"));

    internal static Rid CreateResolvePipeline(RenderingDevice device, Rid shader, Rid target, long format,
        StringName version, CloudPipelinePhase phase)
    {
        using var attachment = new RDPipelineColorBlendStateAttachment { EnableBlend = true,
            SrcColorBlendFactor = RenderingDevice.BlendFactor.One,
            DstColorBlendFactor = RenderingDevice.BlendFactor.OneMinusSrcAlpha, WriteA = false };
        using var blend = new RDPipelineColorBlendState { Attachments = [attachment] };
        using var texture = device.TextureGetFormat(target);
        // gl_SampleID selects sample-frequency resolve without the D3D12-unsupported sample-shading state.
        using var samples = new RDPipelineMultisampleState { SampleCount = texture.Samples };
        using var raster = new RDPipelineRasterizationState();
        using var depth = new RDPipelineDepthStencilState();
        ulong start = CloudPipelineTiming.Start();
        var pipeline = Require(device.RenderPipelineCreate(shader, format, -1, RenderingDevice.RenderPrimitive.Triangles,
            raster, samples, depth, blend), "cloud resolve pipeline");
        CloudPipelineTiming.End(version, phase, "render_pipeline", start);
        return pipeline;
    }

    private Rid[] WeatherSamplers(CloudShaderSource source)
    {
        var samplers = new Rid[source.TextureCount];
        for (int i = 0; i < samplers.Length; i++)
            samplers[i] = source.TextureName(i) switch
            {
                "vapor" => _mipRepeat,
                "pouch_field" or "billows" => _repeat,
                CloudShaderSource.RainInfluenceTable => _nearest,
                _ => _linear
            };
        return samplers;
    }

    private Rid TextureSet(Rid[] textures)
    {
        if (textures.AsSpan().SequenceEqual(_boundWeatherTextures) && _device.UniformSetIsValid(_weatherSet))
            return _weatherSet;
        Godot.Collections.Array<RDUniform> bindings = [];
        for (int i = 0; i < textures.Length; i++)
            bindings.Add(Sampled(i, _weatherSamplers[i], RenderingServer.TextureGetRdTexture(textures[i])));
        _weatherSet = CachedSet(_compute.Trace.Shader, 1, bindings);
        // A viewport can skip draws long enough for the publisher to reuse its previous slot.
        textures.AsSpan().CopyTo(_boundWeatherTextures);
        return _weatherSet;
    }

    private static Rid CachedSet(Rid shader, uint set, Godot.Collections.Array<RDUniform> bindings)
    {
        using var storage = (Godot.Collections.Array)bindings;
        try { return Require(UniformSetCacheRD.GetCache(shader, set, bindings), "uniform set"); }
        finally { foreach (var uniform in bindings) uniform.Dispose(); }
    }

    private void Upload(Rid buffer, ReadOnlySpan<float> values)
    {
        var bytes = MemoryMarshal.AsBytes(values);
        Check(_device.BufferUpdate(buffer, 0, (uint)bytes.Length, bytes), "uniform upload");
    }

    private static RDUniform Buffer(int slot, Rid buffer) => Bind(slot, RenderingDevice.UniformType.UniformBuffer, buffer);
    private static RDUniform Sampled(int slot, Rid sampler, Rid texture) => Bind(slot, RenderingDevice.UniformType.SamplerWithTexture, sampler, texture);

    private static RDUniform Bind(int slot, RenderingDevice.UniformType type, params Rid[] rids)
    {
        var uniform = new RDUniform { Binding = slot, UniformType = type };
        foreach (Rid rid in rids) uniform.AddId(Require(rid, $"binding {slot}"));
        return uniform;
    }

    private static Rid Require(Rid rid, string resource) =>
        rid.IsValid ? rid : throw new InvalidOperationException($"Could not create cloud {resource}.");

    private static void Check(Error result, string operation)
    {
        if (result != Error.Ok) throw new InvalidOperationException($"Cloud {operation} failed: {result}.");
    }

    internal void Release()
    {
        foreach (var pipeline in _drawPipelines.Values) _device.FreeRid(pipeline);
        _drawPipelines.Clear();
        foreach (Rid resource in new[] { _resolve, _camera, _nearest, _linear, _repeat, _mipRepeat })
            if (resource.IsValid) _device.FreeRid(resource);
        if (_ownsCompute) _compute.Release();
    }
}

internal sealed class CloudComputePrograms(RenderingDevice device, CloudShaderPrograms programs, bool compact, int weatherFloats)
{
    private CloudTracePipeline? _trace, _depth, _aurora;
    private Rid _weather;
    private long _uploadedWeather;

    internal CloudTracePipeline Trace => _trace ??= Prepare(CloudShaderPrograms.Version(trace: true, msaa: false, compact));
    internal CloudTracePipeline Depth => _depth ??= Prepare(CloudShaderPrograms.DepthVersion);
    internal CloudTracePipeline Aurora => _aurora ??= Prepare(CloudShaderPrograms.AuroraVersion);
    internal Rid Weather => _weather.IsValid ? _weather : throw new InvalidOperationException("Cloud weather has not been uploaded.");

    internal void UploadWeather(ReadOnlySpan<float> values, long publication)
    {
        if (_weather.IsValid && _uploadedWeather == publication) return;
        if (values.Length != weatherFloats) throw new ArgumentException("Cloud weather buffer does not match its shader layout.", nameof(values));
        var bytes = MemoryMarshal.AsBytes(values);
        if (_weather.IsValid)
        {
            var result = device.BufferUpdate(_weather, 0, (uint)bytes.Length, bytes);
            if (result != Error.Ok) throw new InvalidOperationException($"Cloud weather upload failed: {result}.");
        }
        else
        {
            _weather = device.UniformBufferCreate((uint)bytes.Length, bytes);
            if (!_weather.IsValid) throw new InvalidOperationException("Could not create the cloud weather buffer.");
        }
        _uploadedWeather = publication;
    }

    private CloudTracePipeline Prepare(StringName version)
    {
        ulong start = CloudPipelineTiming.Start();
        if (!CloudStartupWarmup.TryTake(version, programs.Fingerprint, out var pipeline))
            return CloudTracePipeline.CreateCompute(device, programs, version, CloudPipelinePhase.Callback);
        CloudPipelineTiming.End(version, CloudPipelinePhase.Callback,
            version == CloudShaderPrograms.DepthVersion || version == CloudShaderPrograms.AuroraVersion ? "compute_reused" : "trace_reused", start);
        return pipeline;
    }

    internal void Release()
    {
        _trace?.Release(device);
        _depth?.Release(device);
        _aurora?.Release(device);
        _trace = _depth = _aurora = null;
        if (_weather.IsValid) device.FreeRid(_weather);
        _weather = default;
    }
}
