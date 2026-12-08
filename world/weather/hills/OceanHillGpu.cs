using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed partial class OceanHillGpu : IDisposable
{
    internal const string BeginMarker = "ocean-hills.bake.begin", EndMarker = "ocean-hills.bake.end";
    private const int TileCount = 32 * 32;
    private const uint EntityBufferBytes = 64 * 3 * 4 * sizeof(float);
    private const uint TileBufferBytes = TileCount * 2 * sizeof(uint);
    private const uint RollingBufferBytes = OceanHillSystem.RollingWaveCount * 4 * sizeof(float);
    private const int Layers = 2, WorkgroupWidth = 8;
    private const string ProgramPath = "res://world/weather/hills/ocean_hill_bake.glsl";
    private const RenderingDevice.DataFormat Format = RenderingDevice.DataFormat.R16G16B16A16Sfloat;
    private const RenderingDevice.TextureUsageBits Usage = RenderingDevice.TextureUsageBits.StorageBit
        | RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanCopyFromBit;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Bake(Vector4 WarpMean, Vector4I Destination);

    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice()
        ?? throw new NotSupportedException("The ocean hill texture requires an active RenderingDevice.");
    private readonly Rid[] _entities = new Rid[Layers], _tiles = new Rid[Layers],
        _rolling = new Rid[Layers], _bindings = new Rid[Layers];
    private readonly OceanHillSnapshot[] _published = new OceanHillSnapshot[Layers];
    private Rid _shader, _pipeline, _volume;
    private bool _disposed;
    internal Texture3Drd Field { get; } = new();
    internal bool CaptureTimings { get; set; }

    internal OceanHillGpu()
    {
        var source = GD.Load<RDShaderFile>(ProgramPath)
            ?? throw new InvalidOperationException($"Import {ProgramPath} before rendering ocean hills.");
        RenderingServer.CallOnRenderThread(Callable.From(() => Initialize(source)));
    }

    private void Initialize(RDShaderFile source)
    {
        using var spirv = source.GetSpirV();
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        _shader = Require(_device.ShaderCreateFromSpirV(spirv), "shader");
        _pipeline = Require(_device.ComputePipelineCreate(_shader), "pipeline");
        _volume = CreateVolume();
        for (int slot = 0; slot < Layers; slot++)
        {
            _entities[slot] = Require(_device.StorageBufferCreate(EntityBufferBytes), "entities");
            _tiles[slot] = Require(_device.StorageBufferCreate(TileBufferBytes), "tile masks");
            _rolling[slot] = Require(_device.StorageBufferCreate(RollingBufferBytes), "rolling waves");
            _bindings[slot] = CreateBindings(slot);
        }
        Field.TextureRdRid = _volume;
    }

    private Rid CreateVolume()
    {
        if (!_device.TextureIsFormatSupportedForUsage(Format, Usage))
            throw new NotSupportedException("Ocean hills require writable, sampleable RGBA16F textures.");
        using var format = new RDTextureFormat
        {
            Width = OceanHillSystem.Resolution, Height = OceanHillSystem.Resolution, Depth = Layers,
            TextureType = RenderingDevice.TextureType.Type3D, Format = Format, UsageBits = Usage
        };
        using var view = new RDTextureView();
        return Require(_device.TextureCreate(format, view), "space-time volume");
    }

    private Rid CreateBindings(int slot)
    {
        using var texture = Binding(0, RenderingDevice.UniformType.Image, _volume);
        using var entities = Binding(1, RenderingDevice.UniformType.StorageBuffer, _entities[slot]);
        using var tiles = Binding(2, RenderingDevice.UniformType.StorageBuffer, _tiles[slot]);
        using var rolling = Binding(3, RenderingDevice.UniformType.StorageBuffer, _rolling[slot]);
        var bindings = new Godot.Collections.Array<RDUniform> { texture, entities, tiles, rolling };
        using var storage = (Godot.Collections.Array)bindings;
        return Require(_device.UniformSetCreate(bindings, _shader, 0), "kernel bindings");
    }

    private static RDUniform Binding(int slot, RenderingDevice.UniformType type, Rid rid)
    {
        var uniform = new RDUniform { Binding = slot, UniformType = type };
        uniform.AddId(rid);
        return uniform;
    }

    private static Rid Require(Rid rid, string purpose) => rid.IsValid ? rid
        : throw new InvalidOperationException($"Could not create ocean hill {purpose}.");

    internal static float Layer(float blend, int previousSlot)
    {
        ValidateSlot(previousSlot);
        if (!float.IsFinite(blend) || blend < 0f || blend > 1f) throw new ArgumentOutOfRangeException(nameof(blend));
        return previousSlot == 0 ? 0.25f + 0.5f * blend : 0.75f - 0.5f * blend;
    }

    internal void Publish(int slot, OceanHillSnapshot snapshot)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(snapshot);
        ValidateSlot(slot);
        if (ReferenceEquals(_published[slot], snapshot)) return;
        UpdateEvents(slot, snapshot);
        _published[slot] = snapshot;
        bool timed = CaptureTimings;
        RenderingServer.CallOnRenderThread(Callable.From(() => Dispatch(slot, snapshot, timed)));
    }

    private static void ValidateSlot(int slot)
    {
        if ((uint)slot >= Layers) throw new ArgumentOutOfRangeException(nameof(slot));
    }

    private void Dispatch(int slot, OceanHillSnapshot snapshot, bool timed)
    {
        Upload(_entities[slot], MemoryMarshal.AsBytes(snapshot.Entities.AsSpan()));
        Upload(_tiles[slot], MemoryMarshal.AsBytes(snapshot.Bins.AsSpan()));
        Span<Vector4> rolling = stackalloc Vector4[OceanHillSystem.RollingWaveCount];
        rolling.Clear();
        int copyCount = Math.Min(rolling.Length, snapshot.RollingWaves.Length);
        snapshot.RollingWaves.AsSpan(0, copyCount).CopyTo(rolling);
        Upload(_rolling[slot], MemoryMarshal.AsBytes(rolling));
        var bake = new Bake(snapshot.Field, new(slot, 0, 0, 0));
        var constants = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref bake, 1));
        if (timed) _device.CaptureTimestamp(BeginMarker);
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        _device.ComputeListBindUniformSet(list, _bindings[slot], 0);
        _device.ComputeListSetPushConstant(list, constants, (uint)constants.Length);
        const uint groups = OceanHillSystem.Resolution / WorkgroupWidth;
        _device.ComputeListDispatch(list, groups, groups, 1);
        _device.ComputeListEnd();
        if (timed) _device.CaptureTimestamp(EndMarker);
    }

    private void Upload(Rid buffer, ReadOnlySpan<byte> data)
    {
        if (_device.BufferUpdate(buffer, 0, (uint)data.Length, data) != Error.Ok)
            throw new InvalidOperationException("Could not upload the ocean hill snapshot.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RenderingServer.CallOnRenderThread(Callable.From(Release));
    }

    private void Release()
    {
        Field.TextureRdRid = default;
        Field.Dispose();
        foreach (var binding in _bindings) if (binding.IsValid) _device.FreeRid(binding);
        foreach (var buffer in _entities) if (buffer.IsValid) _device.FreeRid(buffer);
        foreach (var buffer in _tiles) if (buffer.IsValid) _device.FreeRid(buffer);
        foreach (var buffer in _rolling) if (buffer.IsValid) _device.FreeRid(buffer);
        if (_volume.IsValid) _device.FreeRid(_volume);
        if (_pipeline.IsValid) _device.FreeRid(_pipeline);
        if (_shader.IsValid) _device.FreeRid(_shader);
    }
}
