using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class FftSurfaceResolve : IDisposable
{
    internal const string SurfaceShader = "res://world/weather/ocean.gdshader";
    private const string ProgramPath = "res://world/weather/fft_surface_resolve.glsl";
    private const int WorkgroupWidth = 8;
    private const RenderingDevice.DataFormat Format = RenderingDevice.DataFormat.R32G32B32A32Sfloat;
    private const RenderingDevice.TextureUsageBits Usage = RenderingDevice.TextureUsageBits.StorageBit
        | RenderingDevice.TextureUsageBits.SamplingBit;
    internal static readonly StringName Field = "fft_resolved_surface", Blend = "fft_resolved_blend";
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice()
        ?? throw new InvalidOperationException("FFT surface resolve requires Forward+.");
    private readonly FftSea _sea;
    private readonly ShaderMaterial _water;
    private readonly Vector2I _size;
    private readonly Texture2Drd _field = new();
    private Rid _shader, _pipeline, _texture, _sampler, _bindings;
    private (ulong Revision, float Blend)? _published;

    internal FftSurfaceResolve(FftSea sea, ShaderMaterial water)
    {
        _sea = sea;
        _water = water;
        var atlas = sea.PublishedAtlas;
        _size = new Vector2I(atlas.GetWidth(), atlas.GetHeight() / 2);
        var source = atlas.GetRid();
        var program = GD.Load<RDShaderFile>(ProgramPath)
            ?? throw new InvalidOperationException($"Import {ProgramPath} before binding the sea.");
        RenderingServer.CallOnRenderThread(Callable.From(() => Initialize(program, source)));
        water.SetShaderParameter(Field, _field);
    }

    private void Initialize(RDShaderFile program, Rid atlas)
    {
        using var code = program.GetSpirV();
        string error = code.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        _shader = Require(_device.ShaderCreateFromSpirV(code), "shader");
        _pipeline = Require(_device.ComputePipelineCreate(_shader), "pipeline");
        using var format = new RDTextureFormat { Width = (uint)_size.X, Height = (uint)_size.Y, Format = Format, UsageBits = Usage };
        using var view = new RDTextureView();
        _texture = Require(_device.TextureCreate(format, view), "texture");
        using var sampling = new RDSamplerState();
        _sampler = Require(_device.SamplerCreate(sampling), "sampler");
        _bindings = Bind(Require(RenderingServer.TextureGetRdTexture(atlas), "source atlas"));
        _field.TextureRdRid = _texture;
    }

    private Rid Bind(Rid source)
    {
        using var input = new RDUniform { Binding = 0, UniformType = RenderingDevice.UniformType.SamplerWithTexture };
        using var output = new RDUniform { Binding = 1, UniformType = RenderingDevice.UniformType.Image };
        input.AddId(_sampler);
        input.AddId(source);
        output.AddId(_texture);
        return Require(_device.UniformSetCreate([input, output], _shader, 0), "bindings");
    }

    internal float PublishedBlend => _published?.Blend ?? -1f;

    internal void Publish(bool visible)
    {
        if (!visible)
        {
            if (_published != null) _water.SetShaderParameter(Blend, -1f);
            _published = null;
            return;
        }
        float weight = _sea.PublishedTiming.X;
        var revision = (_sea.AtlasRevision, weight);
        if (_published == revision) return;
        _published = revision;
        long started = _sea.BeginSnapshotStage();
        RenderingServer.CallOnRenderThread(Callable.From(() => Resolve(weight)));
        _water.SetShaderParameter(Blend, weight);
        _sea.EndSnapshotStage(FftSea.SnapshotStage.PreblendSubmit, started);
    }

    private void Resolve(float weight)
    {
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref weight, 1));
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        _device.ComputeListBindUniformSet(list, _bindings, 0);
        _device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _device.ComputeListDispatch(list, Groups(_size.X), Groups(_size.Y), 1);
        _device.ComputeListEnd();
    }

    private static uint Groups(int size) => (uint)((size + WorkgroupWidth - 1) / WorkgroupWidth);
    private static Rid Require(Rid rid, string purpose) => rid.IsValid ? rid
        : throw new InvalidOperationException($"Could not create FFT surface resolve {purpose}.");

    public void Dispose()
    {
        _water.SetShaderParameter(Blend, -1f);
        _water.SetShaderParameter(Field, default);
        RenderingServer.CallOnRenderThread(Callable.From(Release));
    }

    private void Release()
    {
        _field.TextureRdRid = default;
        _field.Dispose();
        _device.FreeRid(_bindings);
        _device.FreeRid(_sampler);
        _device.FreeRid(_texture);
        _device.FreeRid(_pipeline);
        _device.FreeRid(_shader);
    }
}
