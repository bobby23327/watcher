using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class CloudRenderGpu
{
    private const int GroupSide = 8;
    internal const string TraceStart = "watcher.cloud.trace.";
    internal const string TraceEnd = "watcher.cloud.trace-end";
    internal const string CompositeEnd = "watcher.cloud.composite-end";
    internal const string MsaaEnd = "watcher.cloud.msaa-end";
    private static readonly StringName Context = "watcher_clouds";
    private static readonly StringName SkyBuffers = "sky_buffers";
    private static readonly StringName FogOverBlack = "half_texture";
    private static readonly StringName FogOverWhite = "quarter_texture";
    private const uint Usage = (uint)(RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit);
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice();
    private readonly Dictionary<long, Rid> _drawPipelines = new();
    private readonly record struct HistoryTextures(Rid Color, Rid Geometry, Rid Shafts, Rid Discharge);
    internal readonly record struct ViewTarget(Rid Shader, Rid Color, Rid Depth, Rid FogBlack, Rid FogWhite,
        Vector2I Size, uint Layer, bool Reflection);
    internal readonly record struct ViewPass(ViewTarget Target, Rid Trace, Rid Resolve, Rid Framebuffer, Rid Pipeline);
    private readonly Rid _trace, _resolve, _tracePipeline, _camera, _weather;
    private readonly Rid _nearest, _linear, _repeat, _mipRepeat;
    private readonly Rid[] _weatherSamplers;
    private readonly Rid[] _boundWeatherTextures;
    private Rid _weatherSet;
    private readonly bool _msaa, _compactHistory;
    private long _uploadedWeather;

    internal CloudRenderGpu(CloudShaderSource source, bool msaa, int cameraFloats, int weatherFloats)
    {
        _msaa = msaa;
        _compactHistory = SupportsCompactHistory(_device);
        string header = Header(msaa, _compactHistory);
        (_trace, _tracePipeline) = StartupComputePreparation.TryTakeCloud(msaa, out var prepared)
            ? prepared : CompileTrace(_device, source, msaa);
        using var resolveSource = new RDShaderSource { SourceVertex = header + source.Vertex, SourceFragment = header + source.Resolve };
        _resolve = Compile(resolveSource, RenderingDevice.ShaderStage.Vertex, RenderingDevice.ShaderStage.Fragment);
        _camera = Require(_device.UniformBufferCreate((uint)(sizeof(float) * cameraFloats)), "camera buffer");
        _weather = Require(_device.UniformBufferCreate((uint)(sizeof(float) * weatherFloats)), "weather buffer");
        _nearest = Sampler(false, false, false);
        _linear = Sampler(true, false, false);
        _repeat = Sampler(true, true, false);
        _mipRepeat = Sampler(true, true, true);
        _weatherSamplers = WeatherSamplers(source);
        _boundWeatherTextures = new Rid[source.TextureCount];
    }

    internal static (Rid Shader, Rid Pipeline) CompileTrace(RenderingDevice device, CloudShaderSource source, bool msaa)
    {
        using var shader = new RDShaderSource { SourceCompute = Header(msaa, SupportsCompactHistory(device)) + source.Trace };
        using var spirv = device.ShaderCompileSpirVFromSource(shader);
        return StartupComputePreparation.CompileKernel(device, spirv, "volumetric cloud trace");
    }

    private static string Header(bool msaa, bool compactHistory)
    {
        string header = "#version 450\n";
        if (msaa) header += "#define CLOUD_MSAA\n";
        if (compactHistory) header += "#define CLOUD_COMPACT_HISTORY\n";
        return header;
    }

    private Rid Compile(RDShaderSource source, params RenderingDevice.ShaderStage[] stages)
    {
        using var bytecode = _device.ShaderCompileSpirVFromSource(source);
        foreach (var stage in stages)
        {
            string error = bytecode.GetStageCompileError(stage);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"Volumetric clouds {stage}: {error}");
        }
        return Require(_device.ShaderCreateFromSpirV(bytecode), "shader");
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

    private static bool SupportsCompactHistory(RenderingDevice device) =>
        device.TextureIsFormatSupportedForUsage(RenderingDevice.DataFormat.R32Uint, (RenderingDevice.TextureUsageBits)Usage)
        && device.TextureIsFormatSupportedForUsage(RenderingDevice.DataFormat.R16Sfloat, (RenderingDevice.TextureUsageBits)Usage);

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
        buffers.HasTexture(Context, name) ? buffers.GetTexture(Context, name) :
            Require(buffers.CreateTexture(Context, name, format, Usage,
                RenderingDevice.TextureSamples.Samples1, size, 1, 1, false, false), name);

    internal void UploadWeather(float[] values, long publication)
    {
        if (_uploadedWeather == publication) return;
        Upload(_weather, values);
        _uploadedWeather = publication;
    }

    internal void Draw(RenderSceneBuffersRD buffers, uint view, Vector2I size, ReadOnlySpan<float> camera,
        Rid[] weatherTextures, bool reflection, int outputIndex, CloudRenderEffect.HistoryReset reset,
        bool timing, ref ViewPass pass)
    {
        Upload(_camera, camera);
        Rid depth = buffers.GetDepthLayer(view, _msaa);
        Rid target = buffers.GetColorLayer(view, _msaa);
        var inputs = new ViewTarget(_trace, target, depth, SkyLayer(buffers, FogOverBlack, view),
            SkyLayer(buffers, FogOverWhite, view), size, view, reflection);
        if (inputs != pass.Target || !PassIsValid(pass))
            pass = PrepareView(buffers, inputs, outputIndex);
        Rid textures = TextureSet(weatherTextures);
        if (timing) _device.CaptureTimestamp(TraceStart + reset);
        Trace(size, textures, pass.Trace);
        if (timing) _device.CaptureTimestamp(TraceEnd);
        Resolve(pass);
        if (timing) _device.CaptureTimestamp(CompositeEnd);
        if (_msaa) Check(_device.TextureResolveMultisample(target, buffers.GetColorLayer(view, false)), "MSAA color resolve");
        if (timing) _device.CaptureTimestamp(MsaaEnd);
    }

    private static Rid SkyLayer(RenderSceneBuffersRD buffers, StringName name, uint view) =>
        Require(buffers.GetTextureSlice(SkyBuffers, name, view, 0, 1, 1), "sky fog reference layer");

    internal static bool HasSkyPass(RenderSceneBuffersRD buffers) =>
        buffers.HasTexture(SkyBuffers, FogOverBlack) && buffers.HasTexture(SkyBuffers, FogOverWhite);

    private bool PassIsValid(in ViewPass pass) =>
        _device.UniformSetIsValid(pass.Trace) && _device.UniformSetIsValid(pass.Resolve)
        && _device.FramebufferIsValid(pass.Framebuffer);

    private ViewPass PrepareView(RenderSceneBuffersRD buffers, ViewTarget target, int outputIndex)
    {
        var earlier = Textures(buffers, target.Size, target.Layer, 1 - outputIndex, target.Reflection);
        var later = Textures(buffers, target.Size, target.Layer, outputIndex, target.Reflection);
        var framebuffer = Require(FramebufferCacheRD.GetCacheMultipass([target.Color], [], 1), "color framebuffer");
        return new(target, TraceBindings(target.Depth, earlier, later), ResolveBindings(target, later),
            framebuffer, ResolvePipeline(framebuffer, target.Color));
    }

    private Rid TraceBindings(Rid depth, HistoryTextures earlier, HistoryTextures later)
    {
        Godot.Collections.Array<RDUniform> bindings =
            [Buffer(0, _camera), Buffer(1, _weather), Sampled(2, _nearest, depth),
             Sampled(3, _nearest, earlier.Color), Sampled(4, _nearest, earlier.Geometry),
             Bind(5, RenderingDevice.UniformType.Image, later.Color), Bind(6, RenderingDevice.UniformType.Image, later.Geometry),
             Bind(9, RenderingDevice.UniformType.Image, later.Discharge)];
        if (_compactHistory)
        {
            bindings.Add(Sampled(7, _nearest, earlier.Shafts));
            bindings.Add(Bind(8, RenderingDevice.UniformType.Image, later.Shafts));
        }
        return CachedSet(_trace, 0, bindings);
    }

    private void Trace(Vector2I size, Rid weatherTextures, Rid uniforms)
    {
        var groups = (size + Vector2I.One * (GroupSide - 1)) / GroupSide;
        long compute = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(compute, _tracePipeline);
        _device.ComputeListBindUniformSet(compute, uniforms, 0);
        _device.ComputeListBindUniformSet(compute, weatherTextures, 1);
        _device.ComputeListDispatch(compute, (uint)groups.X, (uint)groups.Y, 1);
        _device.ComputeListEnd();
    }

    private Rid ResolveBindings(ViewTarget target, HistoryTextures output)
    {
        Godot.Collections.Array<RDUniform> bindings = [Buffer(0, _camera), Sampled(2, _nearest, target.Depth),
            Sampled(3, _nearest, output.Color), Sampled(4, _nearest, output.Geometry),
            Sampled(5, _linear, target.FogBlack), Sampled(6, _linear, target.FogWhite), Sampled(9, _nearest, output.Discharge)];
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
        using var attachment = new RDPipelineColorBlendStateAttachment { EnableBlend = true,
            SrcColorBlendFactor = RenderingDevice.BlendFactor.One,
            DstColorBlendFactor = RenderingDevice.BlendFactor.OneMinusSrcAlpha, WriteA = false };
        using var blend = new RDPipelineColorBlendState { Attachments = [attachment] };
        using var texture = _device.TextureGetFormat(target);
        // gl_SampleID selects sample-frequency resolve without the D3D12-unsupported sample-shading state.
        using var samples = new RDPipelineMultisampleState { SampleCount = texture.Samples };
        using var raster = new RDPipelineRasterizationState();
        using var depth = new RDPipelineDepthStencilState();
        pipeline = Require(_device.RenderPipelineCreate(_resolve, format, -1, RenderingDevice.RenderPrimitive.Triangles,
            raster, samples, depth, blend), "cloud resolve pipeline");
        _drawPipelines.Add(format, pipeline);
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
        _weatherSet = CachedSet(_trace, 1, bindings);
        // A viewport can skip draws long enough for the publisher to reuse its previous slot.
        textures.AsSpan().CopyTo(_boundWeatherTextures);
        return _weatherSet;
    }

    private static Rid CachedSet(Rid shader, uint set, Godot.Collections.Array<RDUniform> bindings)
    {
        using var storage = (Godot.Collections.Array)bindings;
        var uniforms = UniformSetCacheRD.GetCache(shader, set, bindings);
        foreach (var uniform in bindings) uniform.Dispose();
        return Require(uniforms, "uniform set");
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
        foreach (Rid resource in new[] { _trace, _resolve, _camera, _weather, _nearest, _linear, _repeat, _mipRepeat })
            _device.FreeRid(resource);
    }
}
