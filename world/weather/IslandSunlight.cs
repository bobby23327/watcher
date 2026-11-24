using Godot;
using System;
using System.Collections.Concurrent;

internal sealed class IslandSunlight
{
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
            var callback = Callable.From<byte[]>(bytes => _samples.Enqueue((epoch, reset, CenterTransmission(bytes, moon))));
            var status = device.TextureGetDataAsync(texture, 0, callback);
            if (status != Error.Ok) throw new InvalidOperationException($"Cannot read island sunlight: {status}.");
        }));
    }

    private void Accept(bool reset, float transmission)
    {
        _earlier = reset ? transmission : Mathf.Lerp(_earlier, _later, _blend);
        _later = transmission;
        _blend = reset ? 1f : 0f;
    }

    private static float CenterTransmission(byte[] rgbaHalf, bool moon)
    {
        const int Side = SeaCloudShadows.MapSide, PixelBytes = 4 * sizeof(ushort);
        if (rgbaHalf.Length != Side * Side * PixelBytes)
            throw new InvalidOperationException("The HDR solar projection requires RGBA half-float texels.");
        float total = 0f;
        for (int y = Side / 2 - 1; y <= Side / 2; y++)
        for (int x = Side / 2 - 1; x <= Side / 2; x++)
            total += (float)BitConverter.ToHalf(rgbaHalf, (y * Side + x) * PixelBytes + (moon ? sizeof(ushort) : 0));
        return total * 0.25f;
    }
}
