using Godot;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

// These dimensions and dispatch sizes are the layout shared with glass_dynamics.glsl.
internal sealed class WetGlassGpu : IDisposable
{
    internal const int BeadCount = 1536, SegmentCount = 4096;
    internal const int BeadRows = 5;
    private const int Columns = 48, Rows = 28, Threads = 64;
    private const int SpatialBins = 48 * 32;
    private const int RetainedStepBuffers = 2;
    private const int ImpactDeadlineOffset = (2 * SpatialBins + 4 * BeadCount + 2 * SegmentCount + 3) * sizeof(uint);
    private const int ScratchBytes = ImpactDeadlineOffset + sizeof(uint);
    private enum Stage { Clear, ClearBins, Move, Bin, FindContact, Collect, Finish }
    internal readonly record struct Step(uint RainSequence, float Seconds, float Time, float Rain, float Aspect, Vector2 Wind);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Forcing(int Stage, uint Tick, float Seconds, float Time, float Rain, float Aspect, Vector2 Wind);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Drain(int Transport, int Reset, float Seconds, float Aspect);
    private static readonly RDShaderFile Dynamics = GD.Load<RDShaderFile>("res://game/storm_optics/glass_dynamics.glsl");
    private static readonly RDShaderFile Transport = GD.Load<RDShaderFile>("res://game/storm_optics/film_transport.glsl");
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice()
        ?? throw new NotSupportedException("Wet glass requires a rendering device.");
    private readonly ConcurrentQueue<List<Step>> _availableSteps = new();
    private Rid _dynamics, _transport, _solve, _flow, _particles, _trails, _scratch, _deposits, _map, _temp;
    private Rid _simulation, _depositPass, _drainPass, _previousMap;
    private long _impactSample;
    private bool _disposed;
    internal Texture2Drd Particles { get; } = new();
    internal Texture2Drd Trails { get; } = new();
    internal Texture2Drd Film { get; } = new();
    internal Texture2Drd PreviousFilm { get; } = new();

    internal WetGlassGpu() => RenderingServer.CallOnRenderThread(Callable.From(Initialize));

    private void Initialize()
    {
        bool initialized = false;
        try
        {
            _dynamics = Shader(Dynamics);
            _transport = Shader(Transport);
            _solve = Require(_device.ComputePipelineCreate(_dynamics), "solver pipeline");
            _flow = Require(_device.ComputePipelineCreate(_transport), "film pipeline");
            CreateState();
            _simulation = Bind(_dynamics, 2, _particles, _trails, _scratch, _deposits);
            _depositPass = Bind(_transport, 3, _map, _temp, _previousMap, _deposits);
            _drainPass = Bind(_transport, 3, _temp, _map, _previousMap, _deposits);
            Particles.TextureRdRid = _particles;
            Trails.TextureRdRid = _trails;
            Film.TextureRdRid = _map;
            PreviousFilm.TextureRdRid = _previousMap;
            initialized = true;
        }
        finally { if (!initialized) ReleaseState(); }
    }

    private Rid Shader(RDShaderFile program)
    {
        using var spirv = (program ?? throw new InvalidOperationException("Missing wet glass compute shader.")).GetSpirV();
        if (!string.IsNullOrEmpty(spirv.CompileErrorCompute)) throw new InvalidOperationException(spirv.CompileErrorCompute);
        return Require(_device.ShaderCreateFromSpirV(spirv), "compute shader");
    }

    private void CreateState()
    {
        _particles = Image(BeadCount, BeadRows, RenderingDevice.DataFormat.R32G32B32A32Sfloat);
        _trails = Image(SegmentCount, 3, RenderingDevice.DataFormat.R32G32B32A32Sfloat);
        _map = Image(Columns, Rows, RenderingDevice.DataFormat.R16G16B16A16Sfloat);
        _temp = Image(Columns, Rows, RenderingDevice.DataFormat.R16G16B16A16Sfloat);
        _previousMap = Image(Columns, Rows, RenderingDevice.DataFormat.R16G16B16A16Sfloat);
        _scratch = Require(_device.StorageBufferCreate(ScratchBytes), "scratch buffer");
        _deposits = Require(_device.StorageBufferCreate(Columns * Rows * 4 * sizeof(int)), "deposit buffer");
    }

    private Rid Image(uint width, uint height, RenderingDevice.DataFormat format)
    {
        using var layout = new RDTextureFormat { Width = width, Height = height, Format = format,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit
                | RenderingDevice.TextureUsageBits.CanCopyFromBit | RenderingDevice.TextureUsageBits.CanUpdateBit
                | RenderingDevice.TextureUsageBits.CanCopyToBit };
        using var view = new RDTextureView();
        return Require(_device.TextureCreate(layout, view), "state texture");
    }

    private Rid Bind(Rid shader, int imageCount, params Rid[] resources)
    {
        var bindings = new Godot.Collections.Array<RDUniform>();
        using var storage = (Godot.Collections.Array)bindings;
        try
        {
            for (int i = 0; i < resources.Length; i++)
            {
                var binding = new RDUniform { Binding = i, UniformType = i < imageCount
                    ? RenderingDevice.UniformType.Image : RenderingDevice.UniformType.StorageBuffer };
                bindings.Add(binding);
                binding.AddId(resources[i]);
            }
            return Require(_device.UniformSetCreate(bindings, shader, 0), "state binding");
        }
        finally { foreach (var binding in bindings) binding.Dispose(); }
    }

    internal List<Step> RentSteps() => _availableSteps.TryDequeue(out var steps) ? steps : new List<Step>();

    internal float ImpactDeadline(int epoch)
    {
        long sample = Volatile.Read(ref _impactSample);
        return (int)(sample >> 32) == epoch ? BitConverter.Int32BitsToSingle((int)sample) : 0f;
    }

    internal void Submit(List<Step> steps, bool reset, int epoch) =>
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            try { Simulate(steps, reset, epoch); }
            finally
            {
                steps.Clear();
                if (_availableSteps.Count < RetainedStepBuffers) _availableSteps.Enqueue(steps);
            }
        }));

    private void Simulate(List<Step> steps, bool reset, int epoch)
    {
        if (!_solve.IsValid) throw new InvalidOperationException("Wet glass has no initialized solver.");
        if (reset) ResetState();
        if (steps.Count == 0) return;
        bool raining = false;
        long list = _device.ComputeListBegin();
        try
        {
            foreach (var step in steps)
            {
                raining |= step.Rain > 0f;
                AdvanceDrops(list, step);
                TransportFilm(list, new(0, 0, step.Seconds, step.Aspect));
            }
        }
        finally { _device.ComputeListEnd(); }
        if (raining) RequestImpactDeadline(epoch);
    }

    private void RequestImpactDeadline(int epoch)
    {
        // The draw gate needs four bytes from the solver. Reading back asynchronously keeps the frame pipeline running.
        var callback = Callable.From<byte[]>(bytes =>
            Volatile.Write(ref _impactSample, ((long)epoch << 32) | BitConverter.ToUInt32(bytes)));
        Error result = _device.BufferGetDataAsync(_scratch, callback, ImpactDeadlineOffset, sizeof(uint));
        if (result != Error.Ok) throw new InvalidOperationException($"Could not read wet glass impact deadline: {result}.");
    }

    private void ResetState()
    {
        long list = _device.ComputeListBegin();
        try
        {
            BindSolver(list);
            AdvanceStage(list, new((int)Stage.Clear, 0, 0, 0, 0, 1, Vector2.Zero), SegmentCount);
        }
        finally { _device.ComputeListEnd(); }
        ClearFilm(_map);
        ClearFilm(_previousMap);
    }

    private void ClearFilm(Rid texture)
    {
        var result = _device.TextureClear(texture, Colors.Black, 0, 1, 0, 1);
        if (result != Error.Ok) throw new InvalidOperationException($"Could not clear wet glass film: {result}.");
    }

    private void AdvanceDrops(long list, Step step)
    {
        BindSolver(list);
        var input = new Forcing(0, step.RainSequence, step.Seconds, step.Time, step.Rain, step.Aspect, step.Wind);
        AdvanceStage(list, input with { Stage = (int)Stage.ClearBins }, SegmentCount);
        AdvanceStage(list, input with { Stage = (int)Stage.Move }, BeadCount);
        AdvanceStage(list, input with { Stage = (int)Stage.Bin }, SegmentCount);
        AdvanceStage(list, input with { Stage = (int)Stage.FindContact }, BeadCount);
        AdvanceStage(list, input with { Stage = (int)Stage.Collect }, SegmentCount);
        AdvanceStage(list, input with { Stage = (int)Stage.Finish }, SegmentCount);
    }

    private void BindSolver(long list)
    {
        _device.ComputeListBindComputePipeline(list, _solve);
        _device.ComputeListBindUniformSet(list, _simulation, 0);
    }

    private void AdvanceStage(long list, Forcing input, int slots) => Dispatch(list, input, (uint)(slots / Threads), 1);

    private void TransportFilm(long list, Drain input)
    {
        _device.ComputeListBindComputePipeline(list, _flow);
        _device.ComputeListBindUniformSet(list, _depositPass, 0);
        Dispatch(list, input, Columns / 8, (Rows + 7) / 8);
        _device.ComputeListBindUniformSet(list, _drainPass, 0);
        Dispatch(list, input with { Transport = 1 }, Columns / 8, (Rows + 7) / 8);
    }

    private void Dispatch<T>(long list, T input, uint groupsX, uint groupsY) where T : unmanaged
    {
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref input, 1));
        _device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _device.ComputeListDispatch(list, groupsX, groupsY, 1);
        _device.ComputeListAddBarrier(list);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RenderingServer.CallOnRenderThread(Callable.From(Release));
    }

    private void Release()
    {
        ReleaseState();
        Particles.Dispose();
        Trails.Dispose();
        Film.Dispose();
        PreviousFilm.Dispose();
    }

    private void ReleaseState()
    {
        Particles.TextureRdRid = Trails.TextureRdRid = Film.TextureRdRid = PreviousFilm.TextureRdRid = default;
        Free(ref _simulation); Free(ref _depositPass); Free(ref _drainPass);
        Free(ref _solve); Free(ref _flow); Free(ref _dynamics); Free(ref _transport);
        Free(ref _scratch); Free(ref _deposits);
        Free(ref _map); Free(ref _temp); Free(ref _previousMap); Free(ref _particles); Free(ref _trails);
    }

    private void Free(ref Rid resource)
    {
        if (resource.IsValid) _device.FreeRid(resource);
        resource = default;
    }

    private static Rid Require(Rid rid, string name) => rid.IsValid ? rid
        : throw new InvalidOperationException($"Could not create wet glass {name}.");
}
