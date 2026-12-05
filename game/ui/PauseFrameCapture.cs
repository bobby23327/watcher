using Godot;
using System;
using System.Buffers.Binary;
using System.Threading;

internal sealed class PauseFrameCapture : IDisposable
{
    private const uint GroupSide = 8;
    private const int PassConstantBytes = 4 * sizeof(int);
    private const string ShaderPath = "res://game/ui/pause_frame.glsl";
    internal const string CopyBegin = "Sea Ink: begin frame copy";
    internal const string BlurBegin = "Sea Ink: begin fog passes";
    internal const string BlurEnd = "Sea Ink: end fog passes";
    private enum Pass { Capture, Downsample, Upsample }
    private RDShaderSpirV _program;
    private readonly bool _measurePasses;
    private readonly object _captureGate = new();
    private Viewport _source;
    private Action<Result> _complete;
    private bool _waitingForDraw, _disposed;
    private int _generation;
    private PauseFrame _unpublished;
    private ComputeResources _pipeline;

    internal abstract record Result
    {
        private Result() { }
        internal sealed record Captured(PauseFrame Frame) : Result;
        internal sealed record Failed(string Detail) : Result;
    }

    private readonly record struct ComputeResources(Rid Shader, Rid Pipeline, Rid Sampler)
    {
        internal bool Ready => Shader.IsValid && Pipeline.IsValid && Sampler.IsValid;

        internal void Release(RenderingDevice device)
        {
            Free(device, Sampler);
            Free(device, Pipeline);
            Free(device, Shader);
        }
    }

    internal PauseFrameCapture(bool measurePasses = false) => _measurePasses = measurePasses;

    internal void Request(Viewport source, Action<Result> complete)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(complete);
        if (_complete != null) throw new InvalidOperationException("A pause frame is already pending.");
        string unavailable = CaptureUnavailability(source);
        if (unavailable.Length != 0)
        {
            complete(new Result.Failed(unavailable));
            return;
        }
        Interlocked.Increment(ref _generation);
        _source = source;
        _complete = complete;
        _waitingForDraw = true;
        RenderingServer.FramePostDraw += Latch;
    }

    private string CaptureUnavailability(Viewport source)
    {
        if (!source.UseHdr2D) return "Pause capture needs a linear HDR 2D viewport.";
        if (RenderingServer.GetRenderingDevice() == null) return "Pause capture needs a rendering device.";
        _program ??= GD.Load<RDShaderFile>(ShaderPath)?.GetSpirV();
        if (_program == null) return "The pause frame compute shader was not imported.";
        string compileError = _program.CompileErrorCompute;
        return string.IsNullOrEmpty(compileError) ? "" : $"The pause frame compute shader failed to compile: {compileError}";
    }

    internal void Cancel()
    {
        PauseFrame abandoned;
        lock (_captureGate)
        {
            Interlocked.Increment(ref _generation);
            abandoned = _unpublished;
            _unpublished = null;
        }
        StopWaitingForDraw();
        _source = null;
        _complete = null;
        abandoned?.Dispose();
    }

    private bool IsCurrent(int generation) => generation == Volatile.Read(ref _generation);

    private void StopWaitingForDraw()
    {
        if (!_waitingForDraw) return;
        RenderingServer.FramePostDraw -= Latch;
        _waitingForDraw = false;
    }

    private void Latch()
    {
        StopWaitingForDraw();
        if (_complete == null) return;
        int generation = _generation;
        try
        {
            var source = _source.GetTexture() ?? throw new InvalidOperationException("The pause viewport has no color texture.");
            Rid color = Require(source.GetRid(), "viewport color");
            var program = _program;
            RenderingServer.CallOnRenderThread(Callable.From(() => LockFrame(color, program, generation)));
        }
        catch (InvalidOperationException failure) { PublishFailure(generation, failure.Message); }
    }

    private void LockFrame(Rid source, RDShaderSpirV program, int generation)
    {
        if (!IsCurrent(generation)) return;
        PauseFrame frame;
        try { frame = CaptureOnRenderThread(source, program, generation); }
        catch (Exception failure) when (failure is InvalidOperationException or OverflowException)
        {
            if (IsCurrent(generation)) Callable.From(() => PublishFailure(generation, failure.Message)).CallDeferred();
            return;
        }
        if (frame == null) return;
        if (StageFrame(generation, frame)) Callable.From(() => PublishFrame(generation)).CallDeferred();
        else frame.Dispose();
    }

    private bool StageFrame(int generation, PauseFrame frame)
    {
        lock (_captureGate)
        {
            if (!IsCurrent(generation)) return false;
            _unpublished = frame;
            return true;
        }
    }

    private PauseFrame CaptureOnRenderThread(Rid source, RDShaderSpirV program, int generation)
    {
        var device = RenderingServer.GetRenderingDevice() ?? throw new InvalidOperationException("The rendering device was lost.");
        Rid texture = Require(RenderingServer.TextureGetRdTexture(source), "source color");
        using var format = device.TextureGetFormat(texture)
            ?? throw new InvalidOperationException("The pause color texture format is unavailable.");
        var pixels = new Vector2I(checked((int)format.Width), checked((int)format.Height));
        if (pixels.X <= 0 || pixels.Y <= 0) throw new InvalidOperationException("The pause color texture has no pixels.");

        if (!IsCurrent(generation)) return null;
        bool retained = _pipeline.Ready;
        var pipeline = retained ? _pipeline : AllocatePipeline(device, program);
        try
        {
            var frame = CaptureTargets(device, pipeline, texture, pixels, generation);
            if (!retained && frame != null && IsCurrent(generation))
            {
                _pipeline = pipeline;
                retained = true;
            }
            return frame;
        }
        finally
        {
            if (!retained) pipeline.Release(device);
        }
    }

    private PauseFrame CaptureTargets(RenderingDevice device, ComputeResources pipeline, Rid source, Vector2I pixels, int generation)
    {
        Rid sharp = default, half = default, mist = default;
        try
        {
            var reduced = (pixels + Vector2I.One) / 2;
            sharp = CreateTargetIfCurrent(device, pixels, generation);
            if (!sharp.IsValid) return null;
            half = CreateTargetIfCurrent(device, reduced, generation);
            if (!half.IsValid) return null;
            mist = CreateTargetIfCurrent(device, pixels, generation);
            if (!mist.IsValid || !IsCurrent(generation)) return null;
            RenderPasses(device, pipeline, source, sharp, half, mist, pixels, reduced);
            if (!IsCurrent(generation)) return null;
            var frame = new PauseFrame(device, sharp, mist);
            sharp = mist = default;
            return frame;
        }
        finally
        {
            Free(device, mist);
            Free(device, half);
            Free(device, sharp);
        }
    }

    private Rid CreateTargetIfCurrent(RenderingDevice device, Vector2I size, int generation)
    {
        // Cancellation and each texture allocation share one boundary.
        lock (_captureGate)
            return IsCurrent(generation) ? CreateTarget(device, size) : default;
    }

    private void RenderPasses(RenderingDevice device, ComputeResources pipeline, Rid source, Rid sharp, Rid half, Rid mist,
        Vector2I pixels, Vector2I reduced)
    {
        if (_measurePasses) device.CaptureTimestamp(CopyBegin);
        Dispatch(device, pipeline, Pass.Capture, source, sharp, pixels);
        if (_measurePasses) device.CaptureTimestamp(BlurBegin);
        Dispatch(device, pipeline, Pass.Downsample, sharp, half, reduced);
        Dispatch(device, pipeline, Pass.Upsample, half, mist, pixels);
        if (_measurePasses) device.CaptureTimestamp(BlurEnd);
    }

    private void PublishFailure(int generation, string detail)
    {
        if (TryTakeCompletion(generation, out var complete)) complete(new Result.Failed(detail));
    }

    private void PublishFrame(int generation)
    {
        PauseFrame frame;
        Action<Result> complete;
        lock (_captureGate)
        {
            if (!TryTakeCompletion(generation, out complete)) return;
            frame = _unpublished ?? throw new InvalidOperationException("The pause texture was not staged.");
            _unpublished = null;
        }
        complete(new Result.Captured(frame));
    }

    private bool TryTakeCompletion(int generation, out Action<Result> complete)
    {
        complete = null;
        if (!IsCurrent(generation) || _complete == null) return false;
        complete = _complete;
        _complete = null;
        _source = null;
        return true;
    }

    private static ComputeResources AllocatePipeline(RenderingDevice device, RDShaderSpirV program)
    {
        var resources = default(ComputeResources);
        try
        {
            resources = resources with { Shader = Require(device.ShaderCreateFromSpirV(program), "shader") };
            resources = resources with { Pipeline = Require(device.ComputePipelineCreate(resources.Shader), "pipeline") };
            using var filter = new RDSamplerState
            {
                MinFilter = RenderingDevice.SamplerFilter.Linear,
                MagFilter = RenderingDevice.SamplerFilter.Linear,
            };
            resources = resources with { Sampler = Require(device.SamplerCreate(filter), "sampler") };
            return resources;
        }
        finally
        {
            if (!resources.Ready) resources.Release(device);
        }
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

    private static void Dispatch(RenderingDevice device, ComputeResources pipeline, Pass pass, Rid input, Rid output, Vector2I size)
    {
        using var sampled = new RDUniform { Binding = 0, UniformType = RenderingDevice.UniformType.SamplerWithTexture };
        sampled.AddId(pipeline.Sampler);
        sampled.AddId(input);
        using var written = new RDUniform { Binding = 1, UniformType = RenderingDevice.UniformType.Image };
        written.AddId(output);
        var set = Require(device.UniformSetCreate([sampled, written], pipeline.Shader, 0), $"{pass} bindings");
        try { Submit(device, pipeline.Pipeline, set, pass, size); }
        finally { device.FreeRid(set); }
    }

    private static void Submit(RenderingDevice device, Rid pipeline, Rid set, Pass pass, Vector2I size)
    {
        byte[] constants = new byte[PassConstantBytes];
        BinaryPrimitives.WriteInt32LittleEndian(constants, (int)pass);
        long compute = device.ComputeListBegin();
        try
        {
            device.ComputeListBindComputePipeline(compute, pipeline);
            device.ComputeListBindUniformSet(compute, set, 0);
            device.ComputeListSetPushConstant(compute, constants, (uint)constants.Length);
            device.ComputeListDispatch(compute, Groups(size.X), Groups(size.Y), 1);
        }
        finally { device.ComputeListEnd(); }
    }

    private static uint Groups(int size) => ((uint)size + GroupSide - 1) / GroupSide;

    private static Rid Require(Rid rid, string name) => rid.IsValid ? rid
        : throw new InvalidOperationException($"Cannot allocate pause frame {name}.");

    private static void Free(RenderingDevice device, Rid rid)
    {
        if (rid.IsValid) device.FreeRid(rid);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Cancel();
        _program = null;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            var device = RenderingServer.GetRenderingDevice();
            if (device != null) _pipeline.Release(device);
            _pipeline = default;
        }));
    }
}
