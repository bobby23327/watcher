using Godot;
using System;

internal sealed class PauseFrame : IDisposable
{
    internal Texture2Drd Sharp { get; }
    internal Texture2Drd Mist { get; }
    private bool _disposed;

    internal PauseFrame(Rid sharp, Rid mist)
    {
        Sharp = Wrap(sharp);
        try { Mist = Wrap(mist); }
        catch
        {
            Unbind(Sharp);
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var sharp = Sharp.TextureRdRid;
        var mist = Mist.TextureRdRid;
        Unbind(Sharp);
        Unbind(Mist);
        Release(sharp, mist);
    }

    private static Texture2Drd Wrap(Rid source)
    {
        var texture = new Texture2Drd();
        try
        {
            texture.TextureRdRid = source;
            return texture;
        }
        catch
        {
            Unbind(texture);
            throw;
        }
    }

    private static void Unbind(Texture2Drd texture)
    {
        texture.TextureRdRid = default;
        texture.Dispose();
    }

    internal static void Release(Rid sharp, Rid mist) => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        var device = RenderingServer.GetRenderingDevice();
        if (device == null) return;
        if (sharp.IsValid) device.FreeRid(sharp);
        if (mist.IsValid) device.FreeRid(mist);
    }));
}
