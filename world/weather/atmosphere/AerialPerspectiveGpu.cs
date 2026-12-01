using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class AerialPerspectiveGpu
{
    private const int VectorFloats = 4;
    private const int MatrixFloats = VectorFloats * VectorFloats;
    private const int MatrixPairFloats = 2 * MatrixFloats;
    private const int CameraFloats = MatrixPairFloats + 5 * VectorFloats;
    private const float KilometresPerMetre = 0.001f;
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice();
    private readonly Rid _shader, _camera, _sampler;
    private readonly bool _msaa;
    private readonly Dictionary<long, Rid> _pipelines = new();
    private readonly Dictionary<uint, Pass> _passes = new();

    private readonly record struct Attachments(Rid Color, Rid Depth, Rid Black, Rid White, Rid Aerial);
    private readonly record struct Pass(Attachments Target, Rid Bindings, Rid Framebuffer, Rid Pipeline);

    internal AerialPerspectiveGpu(string vertex, string fragment, bool msaa)
    {
        _msaa = msaa;
        _shader = Compile(vertex, fragment);
        _camera = Require(_device.UniformBufferCreate(CameraFloats * sizeof(float)), "camera buffer");
        using var sampler = new RDSamplerState { MinFilter = RenderingDevice.SamplerFilter.Linear,
            MagFilter = RenderingDevice.SamplerFilter.Linear, RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge,
            RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge };
        _sampler = Require(_device.SamplerCreate(sampler), "probe sampler");
    }

    internal void Draw(RenderSceneBuffersRD buffers, RenderSceneData scene, uint view,
        in MaritimeAerialPerspective.Frame frame, Rid fogBlack, Rid fogWhite, bool resolveColor)
    {
        UploadCamera(scene, view, frame);
        // The shared descriptor layout still requires a live texture when painted air skips its LUT.
        Rid aerial = frame.Physical ? RenderingServer.TextureGetRdTexture(frame.Aerial) : fogBlack;
        var target = new Attachments(buffers.GetColorLayer(view, _msaa), buffers.GetDepthLayer(view, _msaa),
            fogBlack, fogWhite, aerial);
        if (!_passes.TryGetValue(view, out var pass) || pass.Target != target
            || !_device.UniformSetIsValid(pass.Bindings) || !_device.FramebufferIsValid(pass.Framebuffer))
        {
            pass = CreatePass(target);
            _passes[view] = pass;
        }
        DrawPass(pass);
        if (_msaa && resolveColor)
            Check(_device.TextureResolveMultisample(target.Color, buffers.GetColorLayer(view, false)), "color resolve");
    }

    private Rid Compile(string vertex, string fragment)
    {
        const string version = "#version 450\n";
        string variant = _msaa ? "#define ATM_OPAQUE_MSAA\n" : "";
        using var source = new RDShaderSource { SourceVertex = version + vertex, SourceFragment = version + variant + fragment };
        using var bytecode = _device.ShaderCompileSpirVFromSource(source);
        foreach (var stage in new[] { RenderingDevice.ShaderStage.Vertex, RenderingDevice.ShaderStage.Fragment })
        {
            string error = bytecode.GetStageCompileError(stage);
            if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"Opaque aerial perspective {stage}: {error}");
        }
        return Require(_device.ShaderCreateFromSpirV(bytecode), "shader");
    }

    private void UploadCamera(RenderSceneData scene, uint view, in MaritimeAerialPerspective.Frame frame)
    {
        Span<float> values = stackalloc float[CameraFloats];
        var clip = scene.GetViewProjection(view);
        var pose = scene.GetCamTransform().TranslatedLocal(scene.GetViewEyeOffset(view));
        var orientation = new Projection(new Transform3D(pose.Basis, Vector3.Zero));
        CopyMatrix(clip.Inverse(), values);
        CopyMatrix(orientation, values[MatrixFloats..]);
        PackAtmosphere(values[MatrixPairFloats..], pose.Origin * KilometresPerMetre, clip.W.W == 1f, frame);
        var bytes = MemoryMarshal.AsBytes(values);
        Check(_device.BufferUpdate(_camera, 0, (uint)bytes.Length, bytes), "camera upload");
    }

    private static void PackAtmosphere(Span<float> values, Vector3 eyeKm, bool orthographic, in MaritimeAerialPerspective.Frame frame)
    {
        CloudShaderSource.Copy(values, new(frame.Sun.X, frame.Sun.Y, frame.Sun.Z, orthographic ? 1f : 0f));
        float physical = BitConverter.Int32BitsToSingle(frame.Physical ? 1 : 0);
        CloudShaderSource.Copy(values[VectorFloats..], new(frame.NativeFogLength, frame.BackgroundEnergy, frame.Skylight, physical));
        CloudShaderSource.Copy(values[(2 * VectorFloats)..], new(eyeKm.X, eyeKm.Y, eyeKm.Z, frame.Weather.SeaLevelKm));
        CloudShaderSource.Copy(values[(3 * VectorFloats)..], frame.Weather.Profile);
        CloudShaderSource.Copy(values[(4 * VectorFloats)..], frame.Weather.Front);
    }

    private static void CopyMatrix(Projection matrix, Span<float> values)
    {
        for (int i = 0; i < VectorFloats; i++) CloudShaderSource.Copy(values[(VectorFloats * i)..], matrix[i]);
    }

    private Pass CreatePass(Attachments target)
    {
        using var camera = new RDUniform { Binding = 0, UniformType = RenderingDevice.UniformType.UniformBuffer };
        camera.AddId(_camera);
        using var depth = Sampled(1, target.Depth);
        using var black = Sampled(2, target.Black);
        using var white = Sampled(3, target.White);
        using var aerial = Sampled(4, target.Aerial);
        Godot.Collections.Array<RDUniform> uniforms = [camera, depth, black, white, aerial];
        using var storage = (Godot.Collections.Array)uniforms;
        var bindings = Require(UniformSetCacheRD.GetCache(_shader, 0, uniforms), "texture bindings");
        var framebuffer = Require(FramebufferCacheRD.GetCacheMultipass([target.Color], [], 1), "color target");
        return new Pass(target, bindings, framebuffer, PipelineFor(framebuffer, target.Color));
    }

    private RDUniform Sampled(int slot, Rid texture)
    {
        Require(texture, $"texture for slot {slot}");
        var uniform = new RDUniform { Binding = slot, UniformType = RenderingDevice.UniformType.SamplerWithTexture };
        uniform.AddId(_sampler);
        uniform.AddId(texture);
        return uniform;
    }

    private Rid PipelineFor(Rid framebuffer, Rid color)
    {
        long format = _device.FramebufferGetFormat(framebuffer);
        if (_pipelines.TryGetValue(format, out var pipeline)) return pipeline;
        using var attachment = new RDPipelineColorBlendStateAttachment { EnableBlend = true,
            SrcColorBlendFactor = RenderingDevice.BlendFactor.One,
            DstColorBlendFactor = RenderingDevice.BlendFactor.OneMinusSrcAlpha, WriteA = false };
        using var blend = new RDPipelineColorBlendState { Attachments = [attachment] };
        using var target = _device.TextureGetFormat(color);
        using var msaa = new RDPipelineMultisampleState { SampleCount = target.Samples };
        using var raster = new RDPipelineRasterizationState();
        using var depth = new RDPipelineDepthStencilState();
        pipeline = Require(_device.RenderPipelineCreate(_shader, format, -1,
            RenderingDevice.RenderPrimitive.Triangles, raster, msaa, depth, blend), "opaque blend pipeline");
        _pipelines.Add(format, pipeline);
        return pipeline;
    }

    private void DrawPass(in Pass pass)
    {
        long draw = _device.DrawListBegin(pass.Framebuffer, RenderingDevice.DrawFlags.DefaultAll);
        _device.DrawListBindRenderPipeline(draw, pass.Pipeline);
        _device.DrawListBindUniformSet(draw, pass.Bindings, 0);
        _device.DrawListDraw(draw, false, 1, 3);
        _device.DrawListEnd();
    }

    internal void Release()
    {
        foreach (var pipeline in _pipelines.Values) _device.FreeRid(pipeline);
        _device.FreeRid(_shader);
        _device.FreeRid(_sampler);
        _device.FreeRid(_camera);
        _pipelines.Clear();
        _passes.Clear();
    }

    private static Rid Require(Rid rid, string resource) =>
        rid.IsValid ? rid : throw new InvalidOperationException($"Could not bind aerial perspective {resource}.");

    private static void Check(Error error, string operation)
    {
        if (error != Error.Ok) throw new InvalidOperationException($"Aerial perspective {operation} failed: {error}.");
    }
}
