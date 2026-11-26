using Godot;
using System;
using System.Collections.Concurrent;

internal sealed class IslandSunlight
{
    private const int CropSide = 2;
    private Rid _crop;
    private int _epoch;
    private float _earlier = 1f, _later = 1f;
    private float _blend = 1f;
    private readonly ConcurrentQueue<(int Epoch, bool Reset, float Value)> _samples = new();
    internal float Transmission
    {
        get
        {
            while (_samples.TryDequeue(out var sample))
                if (sample.Epoch == _epoch) Accept(sample.Reset, sample.Value);
            return Mathf.Lerp(_earlier, _later, _blend);
        }
    }

    internal void Advance(float delta) => _blend = Mathf.Min(1f, _blend + delta / SeaCloudShadows.SampleInterval);

    internal void Reset(bool keepLight)
    {
        // Keep the measured light on a weather cut until the new projection has reached the CPU.
        float current = keepLight ? Transmission : 1f;
        _epoch++;
        _earlier = _later = current;
        _blend = 1f;
    }

    internal void Request(Rid viewportTexture, bool reset, bool moon)
    {
        int epoch = _epoch;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            var texture = RenderingServer.TextureGetRdTexture(viewportTexture);
            var device = RenderingServer.GetRenderingDevice();
            if (!_crop.IsValid) _crop = CreateCrop(device);
            const int start = SeaCloudShadows.MapSide / 2 - 1;
            Check(device.TextureCopy(texture, _crop, new Vector3(start, start, 0), Vector3.Zero,
                new Vector3(CropSide, CropSide, 1), 0, 0, 0, 0), "copy");
            var callback = Callable.From<byte[]>(bytes => _samples.Enqueue((epoch, reset, CenterTransmission(bytes, moon))));
            Check(device.TextureGetDataAsync(_crop, 0, callback), "read");
        }));
    }

    internal void ReleaseOnRenderThread() => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        if (!_crop.IsValid) return;
        RenderingServer.GetRenderingDevice().FreeRid(_crop);
        _crop = default;
    }));

    private static Rid CreateCrop(RenderingDevice device)
    {
        using var format = new RDTextureFormat { Width = CropSide, Height = CropSide,
            Format = RenderingDevice.DataFormat.R16G16B16A16Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.CanCopyFromBit | RenderingDevice.TextureUsageBits.CanCopyToBit };
        using var view = new RDTextureView();
        var texture = device.TextureCreate(format, view);
        return texture.IsValid ? texture : throw new InvalidOperationException("Cannot create island sunlight crop.");
    }

    private static void Check(Error error, string operation)
    {
        if (error != Error.Ok) throw new InvalidOperationException($"Cannot {operation} island sunlight: {error}.");
    }

    private void Accept(bool reset, float transmission)
    {
        _earlier = reset ? transmission : Mathf.Lerp(_earlier, _later, _blend);
        _later = transmission;
        _blend = reset ? 1f : 0f;
    }

    private static float CenterTransmission(byte[] rgbaHalf, bool moon)
    {
        const int PixelBytes = 4 * sizeof(ushort);
        if (rgbaHalf.Length != CropSide * CropSide * PixelBytes)
            throw new InvalidOperationException("The HDR solar projection requires RGBA half-float texels.");
        float total = 0f;
        int channel = moon ? sizeof(ushort) : 0;
        for (int pixel = 0; pixel < CropSide * CropSide; pixel++)
            total += (float)BitConverter.ToHalf(rgbaHalf, pixel * PixelBytes + channel);
        return total * 0.25f;
    }
}
