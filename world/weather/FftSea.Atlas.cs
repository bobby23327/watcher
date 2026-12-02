using Godot;
using System;
using System.Runtime.InteropServices;

public partial class FftSea
{
    private const int AtlasEndpointRows = FftSeaSpectrum.LayerRows * FftSeaSpectrum.LayersPerTile * CascadeCount;
    private const int AtlasRows = 2 * AtlasEndpointRows;
    private const int EndpointBytes = Side * AtlasEndpointRows * sizeof(float) * 4;
    private const int AtlasBytes = 2 * EndpointBytes;
    private enum AtlasChange { ReplacePair, AdvanceEndpoint }
    private byte[] _uploadPixels;
    private Image _uploadImage;
    private Texture2D _atlas;
    private SnapshotAtlasGpu _gpuAtlas;

    internal Texture2D PublishedAtlas
    {
        get
        {
            RequirePublishedPair();
            return _atlas;
        }
    }

    private void PublishAtlas(AtlasChange change)
    {
        if (_atlas == null)
        {
            _gpuAtlas = CreateGpuAtlas();
            _atlas = _gpuAtlas?.Texture;
        }
        bool advance = change == AtlasChange.AdvanceEndpoint && _gpuAtlas != null;
        _uploadPixels ??= new byte[AtlasBytes];
        var pixels = _uploadPixels.AsSpan(0, advance ? EndpointBytes : AtlasBytes);
        PackAtlas(pixels, advance);
        if (_gpuAtlas != null) _gpuAtlas.Upload(pixels, advance);
        else PublishImageAtlas(pixels);
    }

    private static SnapshotAtlasGpu CreateGpuAtlas()
    {
        // The editor needs ImageTexture.Update to invalidate its GetImage cache.
        // A separate render thread needs the synchronous texture metadata supplied by ImageTexture.
        if (Engine.IsEditorHint() || !RenderingServer.IsOnRenderThread()) return null;
        var device = RenderingServer.GetRenderingDevice();
        return device != null && SnapshotAtlasGpu.IsSupported(device) ? new SnapshotAtlasGpu(device) : null;
    }

    private void PackAtlas(Span<byte> pixels, bool advance)
    {
        if (!advance)
        {
            PackEndpoint(_lower, pixels[..EndpointBytes]);
            pixels = pixels[EndpointBytes..];
        }
        PackEndpoint(_upper, pixels);
    }

    private static void PackEndpoint(Frame frame, Span<byte> pixels)
    {
        foreach (var tile in frame.Tiles)
        {
            var samples = MemoryMarshal.AsBytes(tile.Samples.AsSpan());
            samples.CopyTo(pixels);
            pixels = pixels[samples.Length..];
        }
    }

    private void PublishImageAtlas(ReadOnlySpan<byte> pixels)
    {
        if (_atlas == null)
        {
            _uploadImage = Image.CreateFromData(Side, AtlasRows, false, Image.Format.Rgbaf, pixels);
            _atlas = ImageTexture.CreateFromImage(_uploadImage);
        }
        else
        {
            _uploadImage.SetData(Side, AtlasRows, false, Image.Format.Rgbaf, pixels);
            ((ImageTexture)_atlas).Update(_uploadImage);
        }
    }

    private sealed class SnapshotAtlasGpu
    {
        private const RenderingDevice.DataFormat Format = RenderingDevice.DataFormat.R32G32B32A32Sfloat;
        private const RenderingDevice.TextureUsageBits StagingUsage = RenderingDevice.TextureUsageBits.CanUpdateBit
            | RenderingDevice.TextureUsageBits.CanCopyFromBit | RenderingDevice.TextureUsageBits.CanCopyToBit;
        private const RenderingDevice.TextureUsageBits SurfaceUsage = StagingUsage | RenderingDevice.TextureUsageBits.SamplingBit;
        private static readonly Vector3 EndpointSize = new(Side, AtlasEndpointRows, 1);
        private static readonly Vector3 UpperOrigin = new(0, AtlasEndpointRows, 0);
        private readonly RenderingDevice _device;
        private Rid _surface, _residentUpper;
        private bool _residentMatchesUpper;
        internal Texture2Drd Texture { get; } = new();

        internal SnapshotAtlasGpu(RenderingDevice device) => _device = device;

        internal static bool IsSupported(RenderingDevice device) => device.TextureIsFormatSupportedForUsage(Format, SurfaceUsage)
            && device.TextureIsFormatSupportedForUsage(Format, StagingUsage);

        internal void Upload(ReadOnlySpan<byte> pixels, bool advance)
        {
            if (!_surface.IsValid) Initialize();
            if (!advance)
            {
                // A run of skipped ticks needs only the full upload. Seed staging when it is next used.
                _residentMatchesUpper = false;
                Update(_surface, pixels);
                return;
            }
            if (!_residentMatchesUpper) Copy(_surface, _residentUpper, UpperOrigin, Vector3.Zero);
            // The rendering graph orders reads and writes of both textures ahead of sampling.
            Copy(_residentUpper, _surface, Vector3.Zero, Vector3.Zero);
            Update(_residentUpper, pixels);
            Copy(_residentUpper, _surface, Vector3.Zero, UpperOrigin);
            _residentMatchesUpper = true;
        }

        private void Initialize()
        {
            _surface = CreateTexture(AtlasRows, SurfaceUsage);
            _residentUpper = CreateTexture(AtlasEndpointRows, StagingUsage);
            Texture.TextureRdRid = _surface;
        }

        private Rid CreateTexture(int rows, RenderingDevice.TextureUsageBits usage)
        {
            using var layout = new RDTextureFormat
            {
                Width = Side, Height = (uint)rows, Format = Format, UsageBits = usage
            };
            using var view = new RDTextureView();
            var texture = _device.TextureCreate(layout, view);
            return texture.IsValid ? texture : throw new InvalidOperationException("Could not create an FFT snapshot texture.");
        }

        private void Copy(Rid source, Rid target, Vector3 from, Vector3 to)
        {
            if (_device.TextureCopy(source, target, from, to, EndpointSize, 0, 0, 0, 0) != Error.Ok)
                throw new InvalidOperationException("Could not copy an FFT snapshot endpoint.");
        }

        private void Update(Rid target, ReadOnlySpan<byte> pixels)
        {
            if (_device.TextureUpdate(target, 0, pixels) != Error.Ok)
                throw new InvalidOperationException("Could not upload FFT snapshot texels.");
        }

        internal void Dispose() => RenderingServer.CallOnRenderThread(Callable.From(Release));

        private void Release()
        {
            Texture.TextureRdRid = default;
            Texture.Dispose();
            if (_residentUpper.IsValid) _device.FreeRid(_residentUpper);
            if (_surface.IsValid) _device.FreeRid(_surface);
        }
    }
}
