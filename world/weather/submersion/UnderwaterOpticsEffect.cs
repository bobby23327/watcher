using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal partial class UnderwaterOpticsEffect : CompositorEffect
{
    private const string ShaderPath = "res://world/weather/submersion/underwater_optics.glsl";
    private const int TileSide = 8;
    private const int FrameVectors = 11;
    private const uint FrameBytes = FrameVectors * 4 * sizeof(float);
    private readonly RDShaderFile _program = GD.Load<RDShaderFile>(ShaderPath)
        ?? throw new InvalidOperationException($"Missing compute shader {ShaderPath}.");
    private readonly object _frameLock = new();
    private readonly Dictionary<(Rid Target, uint View), ViewBinding> _viewBindings = new();
    private WaterFrame _frame;
    private RenderingDevice _device;
    private Pipeline _single, _multisampled;
    private Rid _nearest, _parameters;

    internal readonly record struct WaterFrame(Rid Environment, CoastalWaterOptics.Medium Medium, float EyeDepth,
        Vector3 ToSun, float SunEnergy, float WaveSeconds = 0f, Vector2 VoyageOriginOffset = default);
    private readonly record struct Pipeline(Rid Shader, Rid Compute);
    private readonly record struct Attachments(Rid Color, Rid Depth, Rid Samples)
    {
        internal bool Multisampled => Samples.IsValid;
    }
    private readonly record struct ViewBinding(Attachments Images, Rid UniformSet);

    internal static bool Supported => RenderingServer.GetRenderingDevice() != null
        && RenderingServer.GetCurrentRenderingMethod() == "forward_plus";

    public UnderwaterOpticsEffect()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
        AccessResolvedColor = true;
    }

    internal void Publish(WaterFrame frame)
    {
        lock (_frameLock) _frame = frame;
    }

    public override void _RenderCallback(int stage, RenderData data)
    {
        WaterFrame frame;
        lock (_frameLock) frame = _frame;
        if (data.GetEnvironment() != frame.Environment) return;
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        using var scene = data.GetRenderSceneData();
        var size = buffers.GetInternalSize();
        if (size.X <= 0 || size.Y <= 0) return;
        bool msaa = buffers.GetTextureSamples() != RenderingDevice.TextureSamples.Samples1;
        var pipeline = GetPipeline(msaa);
        var groups = (size + Vector2I.One * (TileSide - 1)) / TileSide;
        for (uint view = 0; view < buffers.GetViewCount(); view++)
            DrawView(buffers, scene, groups, view, frame, pipeline, msaa);
    }

    private void DrawView(RenderSceneBuffersRD buffers, RenderSceneData scene, Vector2I groups, uint view,
        WaterFrame frame, Pipeline pipeline, bool msaa)
    {
        var images = new Attachments(buffers.GetColorLayer(view, false), buffers.GetDepthLayer(view, msaa),
            msaa ? Require(buffers.GetColorLayer(view, true), "multisampled scene color") : default);
        var set = BindView((buffers.GetRenderTarget(), view), images, pipeline.Shader);
        Span<Vector4> constants = stackalloc Vector4[FrameVectors];
        PackConstants(constants, scene, view, frame);
        if (_device.BufferUpdate(_parameters, 0, FrameBytes, MemoryMarshal.AsBytes(constants)) != Error.Ok)
            throw new InvalidOperationException("Cannot upload underwater optics parameters.");
        long commands = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(commands, pipeline.Compute);
        _device.ComputeListBindUniformSet(commands, set, 0);
        _device.ComputeListDispatch(commands, (uint)groups.X, (uint)groups.Y, 1);
        _device.ComputeListEnd();
    }

    private Rid BindView((Rid Target, uint View) key, Attachments images, Rid shader)
    {
        if (_viewBindings.TryGetValue(key, out var binding))
        {
            bool valid = _device.UniformSetIsValid(binding.UniformSet);
            if (valid && binding.Images == images) return binding.UniformSet;
            if (valid) _device.FreeRid(binding.UniformSet);
        }

        var set = CreateViewBinding(images, shader);
        _viewBindings[key] = new(images, set);
        return set;
    }

    private Rid CreateViewBinding(Attachments images, Rid shader)
    {
        using var target = new RDUniform { Binding = 0, UniformType = RenderingDevice.UniformType.Image };
        using var source = new RDUniform { Binding = 1, UniformType = images.Multisampled
            ? RenderingDevice.UniformType.Texture : RenderingDevice.UniformType.SamplerWithTexture };
        using var parameters = new RDUniform { Binding = 2, UniformType = RenderingDevice.UniformType.UniformBuffer };
        using var samples = new RDUniform { Binding = 3, UniformType = RenderingDevice.UniformType.Texture };
        target.AddId(images.Color);
        if (!images.Multisampled) source.AddId(_nearest);
        source.AddId(images.Depth);
        parameters.AddId(_parameters);
        Godot.Collections.Array<RDUniform> uniforms = [target, source, parameters];
        if (images.Multisampled)
        {
            samples.AddId(images.Samples);
            uniforms.Add(samples);
        }
        using var storage = (Godot.Collections.Array)uniforms;
        return Require(_device.UniformSetCreate(uniforms, shader, 0), "view bindings");
    }

    private static void PackConstants(Span<Vector4> constants, RenderSceneData scene, uint view, WaterFrame frame)
    {
        var clip = scene.GetViewProjection(view);
        var inverse = clip.Inverse();
        for (int col = 0; col < 4; col++) constants[col] = inverse[col];
        var pose = scene.GetCamTransform();
        var offset = scene.GetViewEyeOffset(view);
        var worldToView = pose.Basis.Inverse();
        var up = worldToView * Vector3.Up;
        float eyeDepth = frame.EyeDepth - up.Dot(offset);
        constants[4] = Pack(up, frame.Medium.DownwellingScale);
        constants[5] = Pack(frame.Medium.Extinction, eyeDepth);
        constants[6] = Pack(frame.Medium.Scatter, frame.Medium.FarDistance);
        constants[7] = Pack(worldToView * frame.ToSun, frame.SunEnergy);
        var eye = pose * offset;
        constants[8] = Pack(worldToView * Vector3.Right, eye.X + frame.VoyageOriginOffset.X);
        constants[9] = Pack(worldToView * Vector3.Back, eye.Z + frame.VoyageOriginOffset.Y);
        constants[10] = new Vector4(frame.WaveSeconds, 0f, 0f, 0f);
    }

    private static Vector4 Pack(Vector3 v, float w) => new(v.X, v.Y, v.Z, w);

    private Pipeline GetPipeline(bool msaa)
    {
        ref var pipeline = ref (msaa ? ref _multisampled : ref _single);
        if (pipeline.Compute.IsValid) return pipeline;
        EnsureDevice();
        using var spirv = _program.GetSpirV(msaa ? "msaa" : "single");
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (error.Length != 0) throw new InvalidOperationException(error);
        var shader = Require(_device.ShaderCreateFromSpirV(spirv), "shader");
        return pipeline = new(shader, Require(_device.ComputePipelineCreate(shader), "pipeline"));
    }

    private void EnsureDevice()
    {
        if (_device != null) return;
        _device = RenderingServer.GetRenderingDevice() ?? throw new InvalidOperationException("Underwater optics requires Forward+.");
        _parameters = Require(_device.UniformBufferCreate(FrameBytes), "parameter buffer");
        using var sampler = new RDSamplerState { MinFilter = RenderingDevice.SamplerFilter.Nearest,
            MagFilter = RenderingDevice.SamplerFilter.Nearest };
        _nearest = Require(_device.SamplerCreate(sampler), "depth sampler");
    }

    private static Rid Require(Rid rid, string resource) => rid.IsValid ? rid
        : throw new InvalidOperationException($"Cannot create underwater optics {resource}.");

    internal void ReleaseOnRenderThread() => RenderingServer.CallOnRenderThread(Callable.From(Release));

    private void Release()
    {
        if (_device == null) return;
        foreach (var binding in _viewBindings.Values)
            if (_device.UniformSetIsValid(binding.UniformSet)) _device.FreeRid(binding.UniformSet);
        _viewBindings.Clear();
        if (_nearest.IsValid) _device.FreeRid(_nearest);
        if (_parameters.IsValid) _device.FreeRid(_parameters);
        FreePipeline(ref _single);
        FreePipeline(ref _multisampled);
        _nearest = _parameters = default;
        _device = null;
    }

    private void FreePipeline(ref Pipeline pipeline)
    {
        if (pipeline.Compute.IsValid) _device.FreeRid(pipeline.Compute);
        if (pipeline.Shader.IsValid) _device.FreeRid(pipeline.Shader);
        pipeline = default;
    }
}
