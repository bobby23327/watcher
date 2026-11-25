using Godot;
using System;
using System.Threading;

internal partial class ShoreStormTimingDepth : CompositorEffect
{
    internal readonly Texture2Drd Snapshot = new();
    internal Rid ExpectedTarget;
    internal Vector2I ExpectedSize;
    internal ShoreStormTimingQueries Queries;
    internal volatile int Publications;
    internal volatile int CapturedFrame = -1;
    private int _requested;
    private readonly RDShaderFile _source = GD.Load<RDShaderFile>("res://tests/ShoreStormTimingDepth.glsl");
    private RenderingDevice _rd;
    private Rid _shader, _pipeline, _sampler, _snapshot;

    public ShoreStormTimingDepth()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PreTransparent;
        AccessResolvedDepth = true;
    }

    internal void RequestSnapshot() => Interlocked.Exchange(ref _requested, 1);

    public override void _RenderCallback(int stage, RenderData data)
    {
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        if (buffers.GetRenderTarget() != ExpectedTarget) return;
        if (EffectCallbackType == EffectCallbackTypeEnum.PreTransparent) Queries.MarkHalf();
        if (Interlocked.Exchange(ref _requested, 0) == 0) return;
        if (buffers.GetInternalSize() != ExpectedSize || buffers.GetViewCount() != 1)
            throw new InvalidOperationException("Full-resolution spray timing requires a mono camera at native resolution.");
        if (!_snapshot.IsValid) Prepare();
        Copy(buffers.GetDepthLayer(0, false));
        CapturedFrame = Engine.GetFramesDrawn();
        Publications++;
    }

    private void Prepare()
    {
        _rd = RenderingServer.GetRenderingDevice();
        using var spirv = _source.GetSpirV();
        _shader = _rd.ShaderCreateFromSpirV(spirv);
        _pipeline = _rd.ComputePipelineCreate(_shader);
        using var state = new RDSamplerState();
        _sampler = _rd.SamplerCreate(state);
        using var format = new RDTextureFormat { Width = (uint)ExpectedSize.X, Height = (uint)ExpectedSize.Y,
            Format = RenderingDevice.DataFormat.R32Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit };
        using var view = new RDTextureView();
        _snapshot = _rd.TextureCreate(format, view);
        if (!_pipeline.IsValid || !_snapshot.IsValid) throw new InvalidOperationException("Cannot prepare the depth recorder.");
        Snapshot.TextureRdRid = _snapshot;
    }

    private void Copy(Rid depth)
    {
        using var input = new RDUniform { Binding = 0, UniformType = RenderingDevice.UniformType.SamplerWithTexture };
        input.AddId(_sampler);
        input.AddId(depth);
        using var output = new RDUniform { Binding = 1, UniformType = RenderingDevice.UniformType.Image };
        output.AddId(_snapshot);
        var bindings = new Godot.Collections.Array<RDUniform> { input, output };
        var uniforms = UniformSetCacheRD.GetCache(_shader, 0, bindings);
        long list = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, _pipeline);
        _rd.ComputeListBindUniformSet(list, uniforms, 0);
        _rd.ComputeListDispatch(list, (uint)(ExpectedSize.X + 7) / 8, (uint)(ExpectedSize.Y + 7) / 8, 1);
        _rd.ComputeListEnd();
    }

    internal void Release()
    {
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            Snapshot.TextureRdRid = default;
            Snapshot.Dispose();
            if (_rd == null) return;
            foreach (var item in new[] { _snapshot, _pipeline, _shader, _sampler })
                if (item.IsValid) _rd.FreeRid(item);
        }));
    }
}
