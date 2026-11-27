using Godot;
using System;
using System.Runtime.InteropServices;

// These dimensions and dispatch sizes are the layout shared with glass_dynamics.glsl.
internal sealed class WetGlassGpu : IDisposable
{
    internal const int BeadCount = 1536, SegmentCount = 4096;
    internal const int BeadRows = 5;
    private const int Columns = 48, Rows = 28, Threads = 64;
    private const int SpatialBins = 48 * 32;
    private const int ScratchWords = 2 * SpatialBins + 4 * BeadCount + 2 * SegmentCount + 3;
    private enum Stage { Clear, ClearBins, Move, Bin, FindContact, Collect, Finish }
    internal readonly record struct Step(uint Tick, uint RainSequence, float Seconds, float Time, float Rain, float Aspect, Vector2 Wind);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Forcing(int Stage, uint Tick, float Seconds, float Time, float Rain, float Aspect, Vector2 Wind);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Drain(int Transport, int Reset, float Seconds, float Aspect);
    private static readonly RDShaderFile Dynamics = GD.Load<RDShaderFile>("res://game/storm_optics/glass_dynamics.glsl");
    private static readonly RDShaderFile Transport = GD.Load<RDShaderFile>("res://game/storm_optics/film_transport.glsl");
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice();
    private Rid _dynamics, _transport, _solve, _flow, _particles, _trails, _scratch, _deposits, _map, _temp;
    private Rid _simulation, _depositPass, _drainPass;
    internal Texture2Drd Particles { get; } = new();
    internal Texture2Drd Trails { get; } = new();
    internal Texture2Drd Film { get; } = new();

    internal WetGlassGpu() => RenderingServer.CallOnRenderThread(Callable.From(Initialize));

    private void Initialize()
    {
        _dynamics = _device.ShaderCreateFromSpirV(Dynamics.GetSpirV());
        _transport = _device.ShaderCreateFromSpirV(Transport.GetSpirV());
        _solve = _device.ComputePipelineCreate(_dynamics);
        _flow = _device.ComputePipelineCreate(_transport);
        _particles = Image(BeadCount, BeadRows, RenderingDevice.DataFormat.R32G32B32A32Sfloat);
        _trails = Image(SegmentCount, 3, RenderingDevice.DataFormat.R32G32B32A32Sfloat);
        _map = Image(Columns, Rows, RenderingDevice.DataFormat.R16G16B16A16Sfloat);
        _temp = Image(Columns, Rows, RenderingDevice.DataFormat.R16G16B16A16Sfloat);
        _scratch = _device.StorageBufferCreate(ScratchWords * sizeof(uint));
        _deposits = _device.StorageBufferCreate(Columns * Rows * 4 * sizeof(int));
        _simulation = Bind(_dynamics, _particles, _trails, _scratch, _deposits);
        _depositPass = Bind(_transport, _map, _temp, _deposits);
        _drainPass = Bind(_transport, _temp, _map, _deposits);
        if (!_solve.IsValid || !_flow.IsValid) throw new InvalidOperationException("Could not initialize GPU rain dynamics.");
        Particles.TextureRdRid = _particles;
        Trails.TextureRdRid = _trails;
        Film.TextureRdRid = _map;
    }

    private Rid Image(uint width, uint height, RenderingDevice.DataFormat format)
    {
        using var layout = new RDTextureFormat { Width = width, Height = height, Format = format,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit
                | RenderingDevice.TextureUsageBits.CanCopyFromBit | RenderingDevice.TextureUsageBits.CanUpdateBit };
        using var view = new RDTextureView();
        return _device.TextureCreate(layout, view);
    }

    private Rid Bind(Rid shader, params Rid[] resources)
    {
        var bindings = new Godot.Collections.Array<RDUniform>();
        for (int i = 0; i < resources.Length; i++)
        {
            var binding = new RDUniform { Binding = i, UniformType = i < 2
                ? RenderingDevice.UniformType.Image : RenderingDevice.UniformType.StorageBuffer };
            binding.AddId(resources[i]);
            bindings.Add(binding);
        }
        var set = _device.UniformSetCreate(bindings, shader, 0);
        foreach (var binding in bindings) binding.Dispose();
        if (!set.IsValid) throw new InvalidOperationException("Could not bind GPU wet glass state.");
        return set;
    }

    internal void Submit(Step[] steps, bool reset) =>
        RenderingServer.CallOnRenderThread(Callable.From(() => Simulate(steps, reset)));

    private void Simulate(Step[] steps, bool reset)
    {
        long list = _device.ComputeListBegin();
        if (reset)
        {
            AdvanceStage(list, new((int)Stage.Clear, 0, 0, 0, 0, 1, Vector2.Zero), SegmentCount);
            TransportFilm(list, new(0, 1, 0, 1));
        }
        foreach (var step in steps)
        {
            AdvanceDrops(list, step);
            // Two film updates per five 30 Hz ticks keep transport at 12 Hz.
            uint phase = step.Tick % 5;
            if (phase == 2 || phase == 0)
                TransportFilm(list, new(0, 0, step.Seconds * (phase == 2 ? 2 : 3), step.Aspect));
        }
        _device.ComputeListEnd();
    }

    private void AdvanceDrops(long list, Step step)
    {
        var input = new Forcing(0, step.RainSequence, step.Seconds, step.Time, step.Rain, step.Aspect, step.Wind);
        AdvanceStage(list, input with { Stage = (int)Stage.ClearBins }, SegmentCount);
        AdvanceStage(list, input with { Stage = (int)Stage.Move }, BeadCount);
        AdvanceStage(list, input with { Stage = (int)Stage.Bin }, SegmentCount);
        AdvanceStage(list, input with { Stage = (int)Stage.FindContact }, BeadCount);
        AdvanceStage(list, input with { Stage = (int)Stage.Collect }, SegmentCount);
        AdvanceStage(list, input with { Stage = (int)Stage.Finish }, SegmentCount);
    }

    private void AdvanceStage(long list, Forcing input, int slots)
    {
        _device.ComputeListBindComputePipeline(list, _solve);
        _device.ComputeListBindUniformSet(list, _simulation, 0);
        Dispatch(list, input, (uint)(slots / Threads), 1);
    }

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

    public void Dispose() => RenderingServer.CallOnRenderThread(Callable.From(Release));

    private void Release()
    {
        Particles.TextureRdRid = Trails.TextureRdRid = Film.TextureRdRid = default;
        Particles.Dispose();
        Trails.Dispose();
        Film.Dispose();
        foreach (var resource in new[] { _simulation, _depositPass, _drainPass, _solve, _flow, _dynamics, _transport,
                     _scratch, _deposits, _map, _temp, _particles, _trails })
            if (resource.IsValid) _device.FreeRid(resource);
    }
}
