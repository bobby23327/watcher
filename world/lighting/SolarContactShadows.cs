using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal partial class SolarContactShadows : CompositorEffect
{
    private const string RayShader = "res://world/lighting/solar_contact_shadow.gdshaderinc";
    private const string VertexShader = "res://world/weather/cloud_rendering/cloud_resolve_vertex.gdshaderinc";
    private const int CameraFloats = 36;
    private readonly ContactPass[] _passes = new ContactPass[2];
    private readonly object _frameLock = new();
    private readonly string _fragment = LoadSource(RayShader);
    private readonly string _vertex = LoadSource(VertexShader);
    private Rid _environment;
    private Vector4 _sun;

    internal SolarContactShadows()
    {
        // Work on individual opaque samples so thin geometry survives the sky resolve.
        EffectCallbackType = EffectCallbackTypeEnum.PostSky;
        AccessResolvedColor = true;
        AccessResolvedDepth = true;
    }

    private static string LoadSource(string path) => (GD.Load<ShaderInclude>(path)
        ?? throw new InvalidOperationException($"Cannot load solar contact shader source {path}.")).Code;

    internal void Publish(Rid environment, Vector3 toSun, float strength)
    {
        lock (_frameLock)
        {
            _environment = environment;
            _sun = new(toSun.X, toSun.Y, toSun.Z, strength);
        }
    }

    public override void _RenderCallback(int stage, RenderData data)
    {
        Vector4 sun;
        lock (_frameLock)
        {
            if (data.GetEnvironment() != _environment || _sun.W <= 0f) return;
            sun = _sun;
        }
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        using var camera = data.GetRenderSceneData();
        bool msaa = buffers.GetMsaa3D() != RenderingServer.ViewportMsaa.Disabled;
        var pass = _passes[msaa ? 1 : 0] ??= new(_vertex, _fragment, msaa);
        for (uint view = 0; view < buffers.GetViewCount(); view++)
            DrawView(pass, buffers, camera, sun, view, msaa);
    }

    private static void DrawView(ContactPass pass, RenderSceneBuffersRD buffers, RenderSceneData camera,
        Vector4 sun, uint view, bool msaa)
    {
        Span<float> constants = stackalloc float[CameraFloats];
        var clip = camera.GetViewProjection(view);
        WriteProjection(constants, clip);
        WriteProjection(constants[16..], clip.Inverse());
        var toSun = camera.GetCamTransform().Basis.Inverse() * new Vector3(sun.X, sun.Y, sun.Z);
        constants[32] = toSun.X;
        constants[33] = toSun.Y;
        constants[34] = toSun.Z;
        constants[35] = sun.W;
        pass.Draw(buffers.GetColorLayer(view, msaa), buffers.GetDepthLayer(view, msaa),
            buffers.GetColorLayer(view, false), constants);
    }

    private static void WriteProjection(Span<float> values, Projection projection)
    {
        for (int column = 0; column < 4; column++)
        {
            var c = projection[column];
            values[4 * column] = c.X;
            values[4 * column + 1] = c.Y;
            values[4 * column + 2] = c.Z;
            values[4 * column + 3] = c.W;
        }
    }

    internal void ReleaseOnRenderThread()
    {
        lock (_frameLock) _sun = Vector4.Zero;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            foreach (var pass in _passes) pass?.Release();
            Array.Clear(_passes);
        }));
    }

    private sealed class ContactPass
    {
        private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice();
        private readonly Dictionary<long, Rid> _pipelines = new();
        private readonly Rid _shader, _uniforms, _sampler;
        private readonly bool _msaa;

        internal ContactPass(string vertex, string fragment, bool msaa)
        {
            _msaa = msaa;
            _shader = Compile(vertex, fragment);
            _uniforms = Require(_device.UniformBufferCreate(CameraFloats * sizeof(float)), "camera buffer");
            using var sampler = new RDSamplerState();
            _sampler = Require(_device.SamplerCreate(sampler), "depth sampler");
        }

        private Rid Compile(string vertex, string fragment)
        {
            const string version = "#version 450\n";
            string define = _msaa ? "#define CONTACT_MSAA\n" : "";
            using var source = new RDShaderSource { SourceVertex = version + vertex,
                SourceFragment = version + define + fragment };
            using var bytecode = _device.ShaderCompileSpirVFromSource(source);
            foreach (var stage in new[] { RenderingDevice.ShaderStage.Vertex, RenderingDevice.ShaderStage.Fragment })
            {
                string error = bytecode.GetStageCompileError(stage);
                if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
            }
            return Require(_device.ShaderCreateFromSpirV(bytecode), "shader");
        }

        internal void Draw(Rid target, Rid sceneDepth, Rid resolved, ReadOnlySpan<float> constants)
        {
            var bytes = MemoryMarshal.AsBytes(constants);
            Check(_device.BufferUpdate(_uniforms, 0, (uint)bytes.Length, bytes), "upload");
            var framebuffer = Require(FramebufferCacheRD.GetCacheMultipass([target], [], 1), "framebuffer");
            var pipeline = PipelineFor(framebuffer, target);
            using var camera = Binding(0, RenderingDevice.UniformType.UniformBuffer, _uniforms);
            using var depth = Binding(1, RenderingDevice.UniformType.SamplerWithTexture, _sampler, sceneDepth);
            var bindings = UniformSetCacheRD.GetCache(_shader, 0, [camera, depth]);
            long draw = _device.DrawListBegin(framebuffer, RenderingDevice.DrawFlags.DefaultAll);
            _device.DrawListBindRenderPipeline(draw, pipeline);
            _device.DrawListBindUniformSet(draw, bindings, 0);
            _device.DrawListDraw(draw, false, 1, 3);
            _device.DrawListEnd();
            if (_msaa) Check(_device.TextureResolveMultisample(target, resolved), "MSAA resolve");
        }

        private Rid PipelineFor(Rid framebuffer, Rid target)
        {
            long format = _device.FramebufferGetFormat(framebuffer);
            if (_pipelines.TryGetValue(format, out var pipeline)) return pipeline;
            using var attachment = new RDPipelineColorBlendStateAttachment { EnableBlend = true,
                SrcColorBlendFactor = RenderingDevice.BlendFactor.Zero,
                DstColorBlendFactor = RenderingDevice.BlendFactor.OneMinusSrcAlpha, WriteA = false };
            using var blend = new RDPipelineColorBlendState { Attachments = [attachment] };
            using var raster = new RDPipelineRasterizationState();
            using var depth = new RDPipelineDepthStencilState();
            using var image = _device.TextureGetFormat(target);
            using var samples = new RDPipelineMultisampleState { SampleCount = image.Samples };
            pipeline = Require(_device.RenderPipelineCreate(_shader, format, -1,
                RenderingDevice.RenderPrimitive.Triangles, raster, samples, depth, blend), "pipeline");
            _pipelines.Add(format, pipeline);
            return pipeline;
        }

        private static RDUniform Binding(int index, RenderingDevice.UniformType type, params Rid[] resources)
        {
            var binding = new RDUniform { Binding = index, UniformType = type };
            foreach (var resource in resources) binding.AddId(resource);
            return binding;
        }

        private static Rid Require(Rid resource, string operation) => resource.IsValid
            ? resource : throw new InvalidOperationException($"Cannot create solar contact {operation}.");

        private static void Check(Error error, string operation)
        {
            if (error != Error.Ok) throw new InvalidOperationException($"Solar contact {operation}: {error}.");
        }

        internal void Release()
        {
            foreach (var pipeline in _pipelines.Values) _device.FreeRid(pipeline);
            _device.FreeRid(_sampler);
            _device.FreeRid(_uniforms);
            _device.FreeRid(_shader);
        }
    }
}
