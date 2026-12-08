using Godot;
using System;
using System.Threading;

internal sealed class PauseFrame : IDisposable
{
    internal Texture2Drd Sharp { get; }
    internal Texture2Drd Mist { get; }
    private readonly RenderingDevice _device;
    private readonly Rid _sharp, _mist;
    private int _disposed;

    internal PauseFrame(RenderingDevice device, Rid sharp, Rid mist)
    {
        _device = device;
        (_sharp, _mist) = (sharp, mist);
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
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        if (RenderingServer.IsOnRenderThread()) Release();
        else RenderingServer.CallOnRenderThread(Callable.From(Release));
    }

    private void Release()
    {
        try { Unbind(Sharp); }
        finally
        {
            try { Unbind(Mist); }
            finally
            {
                _device.FreeRid(_sharp);
                _device.FreeRid(_mist);
            }
        }
    }

    private static Texture2Drd Wrap(Rid source)
    {
        var texture = new Texture2Drd();
        try
        {
            texture.TextureRdRid = source;
            if (texture.TextureRdRid != source)
                throw new InvalidOperationException("Cannot bind a captured pause texture.");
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
}
