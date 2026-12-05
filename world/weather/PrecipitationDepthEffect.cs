using Godot;
using System;

[Tool]
internal partial class PrecipitationDepthEffect : CompositorEffect
{
    internal const int Side = 256;
    private Texture2Drd _output;
    internal Texture2Drd Depth => _output;
    private PrecipitationDepthEffect _shared;
    private RenderingDevice _device;
    private Rid _shader, _pipeline, _sampler, _depth, _staticLayer, _movingLayer;
    private readonly record struct DepthBinding(Rid Source, Rid Set);
    private DepthBinding _stationaryBinding, _movingBinding;
    private bool _released;

    internal void Initialize()
    {
        Configure();
        _output = new Texture2Drd();
        var program = GD.Load<RDShaderFile>("res://world/weather/precipitation_depth.glsl")
            ?? throw new InvalidOperationException("Precipitation capture requires its depth copy shader.");
        RenderingServer.CallOnRenderThread(Callable.From(() => Create(program)));
    }

    internal void ShareMovingLayer(PrecipitationDepthEffect owner)
    {
        Configure();
        _shared = owner;
    }

    private void Configure()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostOpaque;
        AccessResolvedDepth = true;
    }

    private void Create(RDShaderFile program)
    {
        _device = RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("Rain depth requires a rendering device.");
        bool initialized = false;
        try
        {
            using var spirv = program.GetSpirV();
            if (spirv.CompileErrorCompute.Length != 0) throw new InvalidOperationException(spirv.CompileErrorCompute);
            _shader = Require(_device.ShaderCreateFromSpirV(spirv));
            _pipeline = Require(_device.ComputePipelineCreate(_shader));
            using var sampler = new RDSamplerState();
            _sampler = Require(_device.SamplerCreate(sampler));
            _staticLayer = NewLayer();
            _movingLayer = NewLayer();
            _depth = NewLayer();
            Depth.TextureRdRid = _depth;
            initialized = true;
        }
        finally { if (!initialized) ReleaseResources(); }
    }

    private Rid NewLayer()
    {
        using var layout = new RDTextureFormat { Width = Side, Height = Side, Format = RenderingDevice.DataFormat.R16Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit |
                RenderingDevice.TextureUsageBits.CanCopyToBit | RenderingDevice.TextureUsageBits.CanCopyFromBit };
        using var view = new RDTextureView();
        var layer = Require(_device.TextureCreate(layout, view));
        bool initialized = false;
        try
        {
            if (_device.TextureClear(layer, default, 0, 1, 0, 1) != Error.Ok)
                throw new InvalidOperationException("Could not initialize a rain depth layer.");
            initialized = true;
            return layer;
        }
        finally { if (!initialized) _device.FreeRid(layer); }
    }

    public override void _RenderCallback(int stage, RenderData data)
    {
        var owner = _shared ?? this;
        if (owner._released || !owner._depth.IsValid) return;
        using var buffers = data.GetRenderSceneBuffers() as RenderSceneBuffersRD;
        if (buffers == null || buffers.GetViewCount() == 0 || buffers.GetInternalSize() != Vector2I.One * Side) return;
        var source = buffers.GetDepthLayer(0);
        if (source.IsValid) owner.PublishLayer(source, _shared != null);
    }

    private void PublishLayer(Rid source, bool moving)
    {
        ref var binding = ref (moving ? ref _movingBinding : ref _stationaryBinding);
        if (source != binding.Source || !_device.UniformSetIsValid(binding.Set))
            binding = new(source, CreateBinding(source, moving));
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        _device.ComputeListBindUniformSet(list, binding.Set, 0);
        _device.ComputeListDispatch(list, Side / 8, Side / 8, 1);
        _device.ComputeListEnd();
    }

    private Rid CreateBinding(Rid source, bool moving)
    {
        using var input = new RDUniform { UniformType = RenderingDevice.UniformType.SamplerWithTexture, Binding = 0 };
        input.AddId(_sampler);
        input.AddId(source);
        using var layer = BindImage(1, moving ? _movingLayer : _staticLayer);
        using var other = BindImage(2, moving ? _staticLayer : _movingLayer);
        using var output = BindImage(3, _depth);
        var items = new Godot.Collections.Array<RDUniform> { input, layer, other, output };
        using var storage = (Godot.Collections.Array)items;
        return Require(UniformSetCacheRD.GetCache(_shader, 0, items));
    }

    private static RDUniform BindImage(int binding, Rid texture)
    {
        var uniform = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = binding };
        uniform.AddId(texture);
        return uniform;
    }

    internal void Release() => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        if (_released) return;
        _released = true;
        ReleaseResources();
    }));

    private void ReleaseResources()
    {
        if (_output != null) Depth.TextureRdRid = default;
        _stationaryBinding = _movingBinding = default;
        Free(ref _pipeline);
        Free(ref _shader);
        Free(ref _sampler);
        Free(ref _depth);
        Free(ref _staticLayer);
        Free(ref _movingLayer);
    }

    private void Free(ref Rid resource)
    {
        if (resource.IsValid) _device.FreeRid(resource);
        resource = default;
    }

    private static Rid Require(Rid handle) => handle.IsValid ? handle :
        throw new InvalidOperationException("Could not create a precipitation depth GPU resource.");
}
