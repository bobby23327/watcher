using Godot;
using System;

internal sealed class PauseFrame : IDisposable
{
    internal Texture2Drd Sharp { get; }
    internal Texture2Drd Mist { get; }

    internal PauseFrame(Rid sharp, Rid mist)
    {
        Sharp = new() { TextureRdRid = sharp };
        Mist = new() { TextureRdRid = mist };
    }

    public void Dispose()
    {
        var sharp = Sharp.TextureRdRid;
        var mist = Mist.TextureRdRid;
        Sharp.TextureRdRid = default;
        Mist.TextureRdRid = default;
        Sharp.Dispose();
        Mist.Dispose();
        Release(sharp, mist);
    }

    internal static void Release(Rid sharp, Rid mist) => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        var device = RenderingServer.GetRenderingDevice();
        device.FreeRid(sharp);
        device.FreeRid(mist);
    }));
}
