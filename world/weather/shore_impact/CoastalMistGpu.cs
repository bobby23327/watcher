using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class CoastalMistGpu : IDisposable
{
    internal static readonly Vector3I Grid = new(144, 36, 144);
    internal static readonly Vector3 VoxelMeters = new(1.5f, 0.6f, 1.5f);
    internal static readonly Vector3 SizeMeters = (Vector3)Grid * VoxelMeters;
    internal const string BeginMarker = "shore-mist.field.begin", EndMarker = "shore-mist.field.end";
    private const string AssetRoot = "res://world/weather/shore_impact/";
    private const int CellsPerRow = 256;
    private const int CompactTiles = -1;
    private const int InjectThreads = 64;
    private static readonly Vector3I TileGroups = Grid / new Vector3I(8, 4, 4);
    private static readonly int TileCount = TileGroups.X * TileGroups.Y * TileGroups.Z;
    private readonly RenderingDevice _device;
    private readonly Texture2Drd _history;
    private readonly RDShaderFile _injectFile = LoadKernel("inject_coastal_mist");
    private readonly RDShaderFile _resolveFile = LoadKernel("resolve_coastal_mist");
    private Rid _inject, _resolve, _injectPipeline, _resolvePipeline;
    private Rid _density, _emptyDensity, _accumulator, _tiles, _activeTiles, _indirect;
    private Rid _sampler, _candidates, _injectSet, _resolveSet, _boundWind;
    private int _count;
    private bool _disposed;
    internal Texture3Drd Density { get; } = new();

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Window(Vector4 CornerClock, Vector4 VoxelTide, Vector4 WindActivity, Vector4I GridCount);

    internal CoastalMistGpu(Texture2Drd history)
    {
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _device = RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("Coastal mist needs Forward+.");
        RenderingServer.CallOnRenderThread(Callable.From(Initialize));
    }

    private static RDShaderFile LoadKernel(string name) => GD.Load<RDShaderFile>(AssetRoot + name + ".glsl")
        ?? throw new InvalidOperationException($"Missing coastal mist compute shader {name}.");

    private void Initialize()
    {
        bool initialized = false;
        try
        {
            (_inject, _injectPipeline) = Compile(_injectFile);
            (_resolve, _resolvePipeline) = Compile(_resolveFile);
            using var sampler = new RDSamplerState { MinFilter = RenderingDevice.SamplerFilter.Linear,
                MagFilter = RenderingDevice.SamplerFilter.Linear, RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge,
                RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge };
            _sampler = Require(_device.SamplerCreate(sampler), "mist wind sampler");
            _emptyDensity = CreateDensity(Vector3I.One);
            Density.TextureRdRid = _emptyDensity;
            initialized = true;
        }
        finally
        {
            if (!initialized)
            {
                Density.TextureRdRid = default;
                ReleasePrograms();
            }
        }
    }

    private void EnsureField()
    {
        if (_density.IsValid) return;
        bool initialized = false;
        try
        {
            _density = CreateDensity(Grid);
            _accumulator = ZeroedStorage(Grid.X * Grid.Y * Grid.Z);
            _tiles = ZeroedStorage(TileCount);
            _activeTiles = Require(_device.StorageBufferCreate((uint)TileCount * sizeof(uint)), "active mist tiles");
            uint[] groups = [0, 1, 1];
            var args = MemoryMarshal.AsBytes(groups.AsSpan());
            _indirect = Require(_device.StorageBufferCreate((uint)args.Length, args,
                RenderingDevice.StorageBufferUsage.Indirect), "mist tile dispatch");
            _resolveSet = CreateSet(_resolve, Storage(0, _accumulator), Storage(1, _tiles),
                Binding(2, RenderingDevice.UniformType.Image, _density), Storage(3, _activeTiles));
            Density.TextureRdRid = _density;
            initialized = true;
        }
        finally { if (!initialized) ReleaseField(); }
    }

    private Rid CreateDensity(Vector3I size)
    {
        using var format = new RDTextureFormat { Width = (uint)size.X, Height = (uint)size.Y, Depth = (uint)size.Z,
            TextureType = RenderingDevice.TextureType.Type3D, Format = RenderingDevice.DataFormat.R16Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit |
                RenderingDevice.TextureUsageBits.CanCopyFromBit | RenderingDevice.TextureUsageBits.CanCopyToBit };
        using var view = new RDTextureView();
        var texture = Require(_device.TextureCreate(format, view), "mist R16F density volume");
        bool initialized = false;
        try
        {
            Check(_device.TextureClear(texture, default, 0, 1, 0, 1), "clear the density volume");
            initialized = true;
            return texture;
        }
        finally { if (!initialized) _device.FreeRid(texture); }
    }

    private (Rid Shader, Rid Pipeline) Compile(RDShaderFile source)
    {
        using var spirv = source.GetSpirV();
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        var shader = Require(_device.ShaderCreateFromSpirV(spirv), "mist RD shader");
        Rid pipeline = default;
        try
        {
            pipeline = Require(_device.ComputePipelineCreate(shader), "mist compute pipeline");
            return (shader, pipeline);
        }
        finally { if (!pipeline.IsValid) _device.FreeRid(shader); }
    }

    private Rid ZeroedStorage(int words)
    {
        uint bytes = checked((uint)(words * sizeof(uint)));
        var storage = Require(_device.StorageBufferCreate(bytes), "mist storage buffer");
        bool initialized = false;
        try
        {
            Check(_device.BufferClear(storage, 0, bytes), "clear a storage buffer");
            initialized = true;
            return storage;
        }
        finally { if (!initialized) _device.FreeRid(storage); }
    }

    internal void Rebuild(Vector4[] candidates)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(candidates);
        RenderingServer.CallOnRenderThread(Callable.From(() => UploadCandidates(candidates)));
    }

    private void UploadCandidates(Vector4[] candidates)
    {
        ReleaseInjectSet();
        Free(ref _candidates);
        _count = 0;
        if (candidates.Length == 0) return;
        var data = MemoryMarshal.AsBytes(candidates.AsSpan()).ToArray();
        _candidates = Require(_device.StorageBufferCreate((uint)data.Length, data), "mist shore candidates");
        _count = candidates.Length;
    }

    internal void Advance(Vector3 corner, float clock, float tide, Vector2 wind, float activity, Texture2D localWind,
        bool timed)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Rid windTexture = localWind?.GetRid() ?? default;
        var window = new Window(new Vector4(corner.X, corner.Y, corner.Z, clock),
            new Vector4(VoxelMeters.X, VoxelMeters.Y, VoxelMeters.Z, tide),
            new Vector4(wind.X, wind.Y, activity, windTexture.IsValid ? 1f : 0f), new Vector4I(Grid.X, Grid.Y, Grid.Z, 0));
        RenderingServer.CallOnRenderThread(Callable.From(() => Solve(window, windTexture, timed)));
    }

    private void Solve(Window window, Rid windTexture, bool timed)
    {
        if (_count == 0) return;
        EnsureField();
        BindInjection(windTexture);
        if (timed) _device.CaptureTimestamp(BeginMarker);
        Check(_device.BufferClear(_indirect, 0, sizeof(uint)), "reset the tile dispatch count");
        long list = _device.ComputeListBegin();
        Inject(list, window);
        SetWindow(list, window, CompactTiles);
        _device.ComputeListDispatch(list, (uint)((TileCount + InjectThreads - 1) / InjectThreads), 1, 1);
        _device.ComputeListAddBarrier(list);
        _device.ComputeListBindComputePipeline(list, _resolvePipeline);
        _device.ComputeListBindUniformSet(list, _resolveSet, 0);
        _device.ComputeListDispatchIndirect(list, _indirect, 0);
        _device.ComputeListEnd();
        if (timed) _device.CaptureTimestamp(EndMarker);
    }

    private void Inject(long list, Window window)
    {
        _device.ComputeListBindComputePipeline(list, _injectPipeline);
        _device.ComputeListBindUniformSet(list, _injectSet, 0);
        SetWindow(list, window, _count);
        uint width = (uint)Math.Min(CellsPerRow, _count);
        uint rows = (uint)(_count + CellsPerRow - 1) / CellsPerRow;
        _device.ComputeListDispatch(list, width, CoastalImpactGpu.SpraySlots, rows);
        _device.ComputeListAddBarrier(list);
    }

    private void SetWindow(long list, Window window, int count)
    {
        window = window with { GridCount = new Vector4I(Grid.X, Grid.Y, Grid.Z, count) };
        var data = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref window, 1));
        _device.ComputeListSetPushConstant(list, data, (uint)data.Length);
    }

    private void BindInjection(Rid windTexture)
    {
        if (_boundWind == windTexture && _injectSet.IsValid && _device.UniformSetIsValid(_injectSet)) return;
        ReleaseInjectSet();
        var history = Require(_history.TextureRdRid, "mist strike history");
        var velocity = windTexture.IsValid ? Require(RenderingServer.TextureGetRdTexture(windTexture), "mist wind field") : history;
        _injectSet = CreateSet(_inject, Binding(0, RenderingDevice.UniformType.Image, history), Storage(1, _candidates),
            Storage(2, _accumulator), Storage(3, _tiles), Binding(4, RenderingDevice.UniformType.SamplerWithTexture, _sampler, velocity),
            Storage(5, _activeTiles), Storage(6, _indirect));
        _boundWind = windTexture;
    }

    private Rid CreateSet(Rid shader, params RDUniform[] bindings)
    {
        var layout = new Godot.Collections.Array<RDUniform>(bindings);
        using var storage = (Godot.Collections.Array)layout;
        try { return Require(_device.UniformSetCreate(layout, shader, 0), "mist inputs"); }
        finally { foreach (var binding in bindings) binding.Dispose(); }
    }

    private static RDUniform Storage(int index, Rid id) => Binding(index, RenderingDevice.UniformType.StorageBuffer, id);

    private static RDUniform Binding(int index, RenderingDevice.UniformType type, params Rid[] resources)
    {
        var binding = new RDUniform { Binding = index, UniformType = type };
        foreach (var id in resources) binding.AddId(id);
        return binding;
    }

    private static Rid Require(Rid rid, string resource) => rid.IsValid ? rid
        : throw new InvalidOperationException($"Could not create {resource}.");

    private static void Check(Error error, string operation)
    {
        if (error != Error.Ok) throw new InvalidOperationException($"Coastal mist could not {operation}: {error}.");
    }

    private void ReleaseInjectSet()
    {
        if (_injectSet.IsValid && _device.UniformSetIsValid(_injectSet)) _device.FreeRid(_injectSet);
        _injectSet = default;
    }

    private void Free(ref Rid id)
    {
        if (id.IsValid) _device.FreeRid(id);
        id = default;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RenderingServer.CallOnRenderThread(Callable.From(Release));
    }

    internal void Suspend() => RenderingServer.CallOnRenderThread(Callable.From(ReleaseField));

    private void Release()
    {
        ReleaseField();
        Density.TextureRdRid = default;
        Density.Dispose();
        ReleasePrograms();
        Free(ref _candidates);
    }

    private void ReleaseField()
    {
        if (_density.IsValid) Density.TextureRdRid = _emptyDensity;
        ReleaseInjectSet();
        Free(ref _resolveSet);
        Free(ref _density);
        Free(ref _accumulator);
        Free(ref _tiles);
        Free(ref _activeTiles);
        Free(ref _indirect);
    }

    private void ReleasePrograms()
    {
        Free(ref _injectPipeline);
        Free(ref _resolvePipeline);
        Free(ref _inject);
        Free(ref _resolve);
        Free(ref _sampler);
        Free(ref _emptyDensity);
    }
}
