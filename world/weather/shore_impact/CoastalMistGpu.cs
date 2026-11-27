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
    private static readonly Vector3I TileGroups = Grid / new Vector3I(8, 4, 4);
    private readonly RenderingDevice _device;
    private readonly Texture2Drd _history;
    private readonly Texture2Drd _crestAtShore;
    private readonly RDShaderFile _injectFile = LoadKernel("inject_coastal_mist");
    private readonly RDShaderFile _resolveFile = LoadKernel("resolve_coastal_mist");
    private Rid _inject, _resolve, _injectPipeline, _resolvePipeline;
    private Rid _density, _accumulator, _tiles, _sampler, _candidates, _injectSet, _resolveSet, _boundWind;
    private int _count;
    private bool _disposed;
    internal Texture3Drd Density { get; } = new();

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Window(Vector4 CornerClock, Vector4 VoxelTide, Vector4 WindActivity, Vector4I GridCount);
    [Flags]
    private enum Inputs { RegionalWind = 0, LocalWind = 1, LiveCrest = 2 }

    internal CoastalMistGpu(Texture2Drd history, Texture2Drd crestAtShore)
    {
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _crestAtShore = crestAtShore;
        _device = RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("Coastal mist needs Forward+.");
        RenderingServer.CallOnRenderThread(Callable.From(Initialize));
    }

    private static RDShaderFile LoadKernel(string name) => GD.Load<RDShaderFile>(AssetRoot + name + ".glsl")
        ?? throw new InvalidOperationException($"Missing coastal mist compute shader {name}.");

    private void Initialize()
    {
        (_inject, _injectPipeline) = Compile(_injectFile);
        (_resolve, _resolvePipeline) = Compile(_resolveFile);
        _density = CreateDensity();
        _accumulator = ZeroedStorage(Grid);
        _tiles = ZeroedStorage(TileGroups);
        using var sampler = new RDSamplerState { MinFilter = RenderingDevice.SamplerFilter.Linear,
            MagFilter = RenderingDevice.SamplerFilter.Linear, RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge,
            RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge };
        _sampler = Require(_device.SamplerCreate(sampler), "mist wind sampler");
        _resolveSet = CreateSet(_resolve, Storage(0, _accumulator), Storage(1, _tiles),
            Binding(2, RenderingDevice.UniformType.Image, _density));
        Density.TextureRdRid = _density;
    }

    private Rid CreateDensity()
    {
        using var format = new RDTextureFormat { Width = (uint)Grid.X, Height = (uint)Grid.Y, Depth = (uint)Grid.Z,
            TextureType = RenderingDevice.TextureType.Type3D, Format = RenderingDevice.DataFormat.R16Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit |
                RenderingDevice.TextureUsageBits.CanCopyFromBit | RenderingDevice.TextureUsageBits.CanCopyToBit };
        using var view = new RDTextureView();
        var texture = Require(_device.TextureCreate(format, view), "mist R16F density volume");
        if (_device.TextureClear(texture, new Color(0, 0, 0, 0), 0, 1, 0, 1) != Error.Ok)
        {
            _device.FreeRid(texture);
            throw new InvalidOperationException("Could not clear the coastal mist density volume.");
        }
        return texture;
    }

    private (Rid Shader, Rid Pipeline) Compile(RDShaderFile source)
    {
        using var spirv = source.GetSpirV();
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        var shader = Require(_device.ShaderCreateFromSpirV(spirv), "mist RD shader");
        return (shader, Require(_device.ComputePipelineCreate(shader), "mist compute pipeline"));
    }

    private Rid ZeroedStorage(Vector3I size)
    {
        uint bytes = checked((uint)(size.X * size.Y * size.Z * sizeof(uint)));
        var storage = Require(_device.StorageBufferCreate(bytes), "mist storage buffer");
        if (_device.BufferClear(storage, 0, bytes) != Error.Ok)
            throw new InvalidOperationException("Could not clear the coastal mist storage buffer.");
        return storage;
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
        _count = candidates.Length;
        if (_count == 0) return;
        var data = MemoryMarshal.AsBytes(candidates.AsSpan()).ToArray();
        _candidates = Require(_device.StorageBufferCreate((uint)data.Length, data), "mist shore candidates");
    }

    internal void Advance(Vector3 corner, float clock, float tide, Vector2 wind, float activity, Texture2D localWind,
        bool timed)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Rid windTexture = localWind?.GetRid() ?? default;
        var inputs = windTexture.IsValid ? Inputs.LocalWind : Inputs.RegionalWind;
        if (_crestAtShore != null) inputs |= Inputs.LiveCrest;
        var window = new Window(new Vector4(corner.X, corner.Y, corner.Z, clock),
            new Vector4(VoxelMeters.X, VoxelMeters.Y, VoxelMeters.Z, tide),
            new Vector4(wind.X, wind.Y, activity, (int)inputs), new Vector4I(Grid.X, Grid.Y, Grid.Z, 0));
        RenderingServer.CallOnRenderThread(Callable.From(() => Solve(window, windTexture, timed)));
    }

    private void Solve(Window window, Rid windTexture, bool timed)
    {
        if (_count == 0) return;
        BindInjection(windTexture);
        if (timed) _device.CaptureTimestamp(BeginMarker);
        long list = _device.ComputeListBegin();
        Inject(list, window with { GridCount = new Vector4I(Grid.X, Grid.Y, Grid.Z, _count) });
        _device.ComputeListAddBarrier(list);
        _device.ComputeListBindComputePipeline(list, _resolvePipeline);
        _device.ComputeListBindUniformSet(list, _resolveSet, 0);
        _device.ComputeListDispatch(list, (uint)TileGroups.X, (uint)TileGroups.Y, (uint)TileGroups.Z);
        _device.ComputeListEnd();
        if (timed) _device.CaptureTimestamp(EndMarker);
    }

    private void Inject(long list, Window window)
    {
        _device.ComputeListBindComputePipeline(list, _injectPipeline);
        _device.ComputeListBindUniformSet(list, _injectSet, 0);
        var data = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref window, 1));
        _device.ComputeListSetPushConstant(list, data, (uint)data.Length);
        uint width = (uint)Math.Min(CellsPerRow, _count);
        uint rows = (uint)(_count + CellsPerRow - 1) / CellsPerRow;
        _device.ComputeListDispatch(list, width, CoastalImpactGpu.SpraySlots, rows);
    }

    private void BindInjection(Rid windTexture)
    {
        if (_boundWind == windTexture && _injectSet.IsValid && _device.UniformSetIsValid(_injectSet)) return;
        ReleaseInjectSet();
        var history = Require(_history.TextureRdRid, "mist strike history");
        var velocity = windTexture.IsValid ? Require(RenderingServer.TextureGetRdTexture(windTexture), "mist wind field") : history;
        var crest = _crestAtShore == null ? history : Require(_crestAtShore.TextureRdRid, "mist crest heights");
        _injectSet = CreateSet(_inject, Binding(0, RenderingDevice.UniformType.Image, history), Storage(1, _candidates),
            Storage(2, _accumulator), Storage(3, _tiles), Binding(4, RenderingDevice.UniformType.SamplerWithTexture, _sampler, velocity),
            Binding(5, RenderingDevice.UniformType.SamplerWithTexture, _sampler, crest));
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

    private void Release()
    {
        Density.TextureRdRid = default;
        Density.Dispose();
        ReleaseInjectSet();
        Free(ref _resolveSet);
        Free(ref _injectPipeline);
        Free(ref _resolvePipeline);
        Free(ref _inject);
        Free(ref _resolve);
        Free(ref _density);
        Free(ref _sampler);
        Free(ref _candidates);
        Free(ref _accumulator);
        Free(ref _tiles);
    }
}
