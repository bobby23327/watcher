using Godot;
using System;

internal sealed class PauseFrameCapture : IDisposable
{
    private const uint GroupSide = 8;
    internal const string CopyBegin = "Sea Ink: begin frame copy";
    internal const string BlurBegin = "Sea Ink: begin fog passes";
    internal const string BlurEnd = "Sea Ink: end fog passes";
    private enum Pass : byte { Capture, Downsample, Upsample }
    private readonly RDShaderSpirV _program;
    private readonly bool _measurePasses;
    private Viewport _source;
    private Action<PauseFrame> _ready;
    private bool _waitingForDraw;
    private int _generation;
    private Rid _shader, _pipeline, _sampler;

    internal PauseFrameCapture(bool measurePasses = false)
    {
        _measurePasses = measurePasses;
        var file = GD.Load<RDShaderFile>("res://game/ui/pause_frame.glsl")
            ?? throw new InvalidOperationException("The pause frame compute shader was not imported.");
        _program = file.GetSpirV();
    }

    internal void Request(Viewport source, Action<PauseFrame> ready)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(ready);
        if (!source.UseHdr2D) throw new InvalidOperationException("Pause capture needs a linear HDR 2D viewport.");
        if (_ready != null) throw new InvalidOperationException("A pause frame is already pending.");
        _source = source;
        _ready = ready;
        _waitingForDraw = true;
        RenderingServer.FramePostDraw += Latch;
    }

    internal void Cancel()
    {
        _generation++;
        StopWaitingForDraw();
        _source = null;
        _ready = null;
    }

    private void StopWaitingForDraw()
    {
        if (!_waitingForDraw) return;
        RenderingServer.FramePostDraw -= Latch;
        _waitingForDraw = false;
    }

    private void Latch()
    {
        StopWaitingForDraw();
        var source = _source.GetTexture().GetRid();
        int generation = _generation;
        RenderingServer.CallOnRenderThread(Callable.From(() => LockFrame(source, generation)));
    }

    private void LockFrame(Rid source, int generation)
    {
        var device = RenderingServer.GetRenderingDevice();
        var texture = Require(RenderingServer.TextureGetRdTexture(source), "source color");
        Initialize(device);
        using var format = device.TextureGetFormat(texture);
        var pixels = new Vector2I(checked((int)format.Width), checked((int)format.Height));
        var reduced = (pixels + Vector2I.One) / 2;
        var sharp = CreateTarget(device, pixels);
        var half = CreateTarget(device, reduced);
        var mist = CreateTarget(device, pixels);
        if (_measurePasses) device.CaptureTimestamp(CopyBegin);
        Dispatch(device, Pass.Capture, texture, sharp, pixels);
        if (_measurePasses) device.CaptureTimestamp(BlurBegin);
        Dispatch(device, Pass.Downsample, sharp, half, reduced);
        Dispatch(device, Pass.Upsample, half, mist, pixels);
        if (_measurePasses) device.CaptureTimestamp(BlurEnd);
        device.FreeRid(half);
        Callable.From(() => Publish(generation, sharp, mist)).CallDeferred();
    }

    private void Publish(int generation, Rid sharp, Rid mist)
    {
        if (generation != _generation)
        {
            PauseFrame.Release(sharp, mist);
            return;
        }
        var ready = _ready;
        _ready = null;
        _source = null;
        ready(new PauseFrame(sharp, mist));
    }

    private void Initialize(RenderingDevice device)
    {
        if (_pipeline.IsValid) return;
        _shader = Require(device.ShaderCreateFromSpirV(_program), "shader");
        _pipeline = Require(device.ComputePipelineCreate(_shader), "pipeline");
        using var filter = new RDSamplerState
        {
            MinFilter = RenderingDevice.SamplerFilter.Linear,
            MagFilter = RenderingDevice.SamplerFilter.Linear,
        };
        _sampler = Require(device.SamplerCreate(filter), "sampler");
    }

    private static Rid CreateTarget(RenderingDevice device, Vector2I size)
    {
        using var format = new RDTextureFormat
        {
            Width = (uint)size.X,
            Height = (uint)size.Y,
            Format = RenderingDevice.DataFormat.R16G16B16A16Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit
                | RenderingDevice.TextureUsageBits.CanCopyFromBit,
        };
        using var view = new RDTextureView();
        return Require(device.TextureCreate(format, view), "linear pause texture");
    }

    private void Dispatch(RenderingDevice device, Pass pass, Rid input, Rid output, Vector2I size)
    {
        using var sampled = new RDUniform { Binding = 0, UniformType = RenderingDevice.UniformType.SamplerWithTexture };
        sampled.AddId(_sampler);
        sampled.AddId(input);
        using var written = new RDUniform { Binding = 1, UniformType = RenderingDevice.UniformType.Image };
        written.AddId(output);
        var set = Require(device.UniformSetCreate([sampled, written], _shader, 0), $"{pass} bindings");
        byte[] constants = [(byte)pass, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        long compute = device.ComputeListBegin();
        device.ComputeListBindComputePipeline(compute, _pipeline);
        device.ComputeListBindUniformSet(compute, set, 0);
        device.ComputeListSetPushConstant(compute, constants, (uint)constants.Length);
        device.ComputeListDispatch(compute, Groups(size.X), Groups(size.Y), 1);
        device.ComputeListEnd();
        device.FreeRid(set);
    }

    private static uint Groups(int size) => ((uint)size + GroupSide - 1) / GroupSide;

    private static Rid Require(Rid rid, string name) => rid.IsValid ? rid
        : throw new InvalidOperationException($"Cannot allocate pause frame {name}.");

    public void Dispose()
    {
        Cancel();
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            var device = RenderingServer.GetRenderingDevice();
            if (_sampler.IsValid) device.FreeRid(_sampler);
            if (_pipeline.IsValid) device.FreeRid(_pipeline);
            if (_shader.IsValid) device.FreeRid(_shader);
        }));
    }
}
