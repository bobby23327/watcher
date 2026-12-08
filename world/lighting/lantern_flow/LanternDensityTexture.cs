using Godot;
using System;
using System.Numerics;
using Vector3 = Godot.Vector3;

internal sealed class LanternDensityTexture : IDisposable
{
    private const int Width = LanternFlowDomain.Width, Height = LanternFlowDomain.Height, Depth = LanternFlowDomain.Depth;
    private const int SliceBytes = Width * Height;
    private const uint AllSlices = (1u << Depth) - 1;
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice();
    private readonly object _publication = new();
    private readonly Callable _flush;
    private readonly Rid[] _transfers = new Rid[BitOperations.Log2(Depth) + 1];
    private byte[] _pending = new byte[SliceBytes * Depth], _upload = new byte[SliceBytes * Depth];
    private uint _dirty;
    private Rid _density;
    private bool _disposed;
    public Texture3Drd Texture { get; } = new LanternDensityVolume();

    public LanternDensityTexture(byte[] data)
    {
        ValidateSize(data);
        data.AsSpan().CopyTo(_pending);
        _dirty = AllSlices;
        _flush = Callable.From(Flush);
        RenderingServer.CallOnRenderThread(Callable.From(Initialize));
    }

    private void Initialize()
    {
        _density = Allocate(Depth, RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanCopyToBit);
        Flush();
        Texture.TextureRdRid = _density;
    }

    public void Upload(ReadOnlySpan<byte> previous, ReadOnlySpan<byte> data)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateSize(previous);
        ValidateSize(data);
        uint dirty = ChangedSlices(previous, data);
        if (dirty == 0) return;
        bool schedule;
        lock (_publication)
        {
            schedule = _dirty == 0;
            _dirty |= dirty;
            if (dirty == AllSlices) data.CopyTo(_pending);
            else
                for (int z = 0; z < Depth; z++)
                    if ((dirty & (1u << z)) != 0)
                        data.Slice(z * SliceBytes, SliceBytes).CopyTo(_pending.AsSpan(z * SliceBytes, SliceBytes));
        }
        if (schedule) RenderingServer.CallOnRenderThread(_flush);
    }

    private static uint ChangedSlices(ReadOnlySpan<byte> previous, ReadOnlySpan<byte> data)
    {
        uint dirty = 0;
        for (int z = 0; z < Depth; z++)
            if (!data.Slice(z * SliceBytes, SliceBytes).SequenceEqual(previous.Slice(z * SliceBytes, SliceBytes)))
                dirty |= 1u << z;
        return dirty;
    }

    private void Flush()
    {
        uint dirty;
        lock (_publication)
        {
            (_pending, _upload) = (_upload, _pending);
            dirty = _dirty;
            _dirty = 0;
        }
        if (dirty == AllSlices)
        {
            Check(_device.TextureUpdate(_density, 0, _upload));
            return;
        }
        while (dirty != 0)
        {
            int start = BitOperations.TrailingZeroCount(dirty);
            int length = BitOperations.TrailingZeroCount(~(dirty >> start));
            UploadRun(start, length);
            dirty &= ~(((1u << length) - 1) << start);
        }
    }

    private void UploadRun(int start, int length)
    {
        // Reuse power-of-two staging volumes so contiguous dirty slices need only a few transfers.
        while (length > 0)
        {
            int level = BitOperations.Log2((uint)length);
            int slices = 1 << level;
            ref Rid transfer = ref _transfers[level];
            if (!transfer.IsValid) transfer = Allocate(slices, 0);
            Check(_device.TextureUpdate(transfer, 0, _upload.AsSpan(start * SliceBytes, slices * SliceBytes)));
            Check(_device.TextureCopy(transfer, _density, Vector3.Zero, new(0, 0, start),
                new(Width, Height, slices), 0, 0, 0, 0));
            start += slices;
            length -= slices;
        }
    }

    private Rid Allocate(int depth, RenderingDevice.TextureUsageBits usage)
    {
        using var format = new RDTextureFormat
        {
            Width = Width, Height = Height, Depth = (uint)depth, TextureType = RenderingDevice.TextureType.Type3D,
            Format = RenderingDevice.DataFormat.R8Unorm,
            UsageBits = usage | RenderingDevice.TextureUsageBits.CanUpdateBit | RenderingDevice.TextureUsageBits.CanCopyFromBit,
        };
        using var view = new RDTextureView();
        var rid = _device.TextureCreate(format, view);
        return rid.IsValid ? rid : throw new InvalidOperationException("Cannot allocate lantern fog density storage.");
    }

    private static void Check(Error status)
    {
        if (status != Error.Ok) throw new InvalidOperationException($"Cannot transfer lantern fog density: {status}.");
    }

    private static void ValidateSize(ReadOnlySpan<byte> data)
    {
        if (data.Length != SliceBytes * Depth)
            throw new ArgumentException("Density snapshot must match the lantern grid.", nameof(data));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RenderingServer.CallOnRenderThread(Callable.From(Release));
    }

    private void Release()
    {
        Texture.TextureRdRid = default;
        Texture.Dispose();
        if (_density.IsValid) _device.FreeRid(_density);
        foreach (var transfer in _transfers)
            if (transfer.IsValid) _device.FreeRid(transfer);
    }
}

internal sealed partial class LanternDensityVolume : Texture3Drd
{
    public override Godot.Collections.Array<Image> _GetData()
    {
        const int width = LanternFlowDomain.Width, height = LanternFlowDomain.Height;
        const int sliceBytes = width * height;
        // Texture3DRD leaves volume readback to the resource owner.
        byte[] data = RenderingServer.GetRenderingDevice().TextureGetData(TextureRdRid, 0);
        Godot.Collections.Array<Image> layers = [];
        for (int z = 0; z < LanternFlowDomain.Depth; z++)
            layers.Add(Image.CreateFromData(width, height, false, Image.Format.R8, data.AsSpan(z * sliceBytes, sliceBytes)));
        return layers;
    }
}
