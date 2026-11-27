using Godot;
using System;
using System.Collections.Concurrent;

internal partial class SkyDiffuseIrradiance : Node
{
    private const int Side = 16;
    private const float IntervalSeconds = 1f;
    private readonly ConcurrentQueue<(int Epoch, SkyDiffuseCoefficients Coefficients)> _samples = new();
    private SeaSkyCapturePass _capture;
    private SubViewport _view;
    private Rid _readback;
    private bool _queued, _waiting;
    private int _epoch;
    private float _age = IntervalSeconds;
    private Vector3 _anchor;

    internal SkyDiffuseCoefficients Coefficients { get; private set; }
    internal bool HasSample { get; private set; }
    internal event Action<SkyDiffuseCoefficients> Changed;

    public override void _EnterTree() => RenderingServer.FramePostDraw += ReadCapture;

    public override void _ExitTree()
    {
        RenderingServer.FramePostDraw -= ReadCapture;
        _epoch++;
        HasSample = _queued = _waiting = false;
        _age = IntervalSeconds;
        RenderingServer.CallOnRenderThread(Callable.From(ReleaseReadback));
    }

    internal void Bind(ShaderMaterial sky, Vector3 stationAnchor)
    {
        ArgumentNullException.ThrowIfNull(sky);
        if (sky.Shader == null) throw new ArgumentException("Sky diffuse capture needs a sky shader.", nameof(sky));
        if (_capture != null) throw new InvalidOperationException("Sky diffuse capture is already bound.");
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Sky diffuse capture requires a rendering device.");
        SetAnchor(stationAnchor);
        _capture = new SeaSkyCapturePass(sky, Side);
        _view = new SubViewport { Name = "DiffuseSky", Size = new Vector2I(Side, Side), Disable3D = true,
            UseHdr2D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        _view.AddChild(new ColorRect { Size = _view.Size, Material = _capture.Material });
        AddChild(_view);
    }

    internal void SetAnchor(Vector3 stationAnchor)
    {
        if (!stationAnchor.IsFinite()) throw new ArgumentOutOfRangeException(nameof(stationAnchor));
        if (stationAnchor == _anchor) return;
        _anchor = stationAnchor;
        _epoch++;
        _age = IntervalSeconds;
        _waiting = false;
    }

    internal void Invalidate()
    {
        _epoch++;
        if (_queued) _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
        HasSample = _queued = _waiting = false;
        _age = IntervalSeconds;
    }

    internal void Update(float realSeconds)
    {
        if (_capture == null) throw new InvalidOperationException("Bind the sky before sampling diffuse irradiance.");
        if (realSeconds < 0f || !float.IsFinite(realSeconds)) throw new ArgumentOutOfRangeException(nameof(realSeconds));
        while (_samples.TryDequeue(out var sample))
        {
            if (sample.Epoch != _epoch) continue;
            Coefficients = sample.Coefficients;
            HasSample = true;
            _waiting = false;
            Changed?.Invoke(Coefficients);
        }
        _age += realSeconds;
        if (!_waiting && _age >= IntervalSeconds) QueueCapture();
    }

    private void QueueCapture()
    {
        _capture.CopyFromSky(_anchor);
        _capture.IgnoreLightning();
        _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _waiting = _queued = true;
        _age = 0;
    }

    private void ReadCapture()
    {
        if (!_queued) return;
        _queued = false;
        int epoch = _epoch;
        var source = _view.GetTexture().GetRid();
        RenderingServer.CallOnRenderThread(Callable.From(() => ReadOnRenderThread(source, epoch)));
    }

    private void ReadOnRenderThread(Rid capture, int epoch)
    {
        var device = RenderingServer.GetRenderingDevice();
        if (!_readback.IsValid) _readback = CreateReadback(device);
        var source = RenderingServer.TextureGetRdTexture(capture);
        Check(device.TextureCopy(source, _readback, Vector3.Zero, Vector3.Zero, new Vector3(Side, Side, 1), 0, 0, 0, 0),
            "copy");
        var callback = Callable.From<byte[]>(pixels => _samples.Enqueue((epoch, SkyDiffuseCoefficients.Project(pixels, Side))));
        Check(device.TextureGetDataAsync(_readback, 0, callback), "read");
    }

    private static Rid CreateReadback(RenderingDevice device)
    {
        using var format = new RDTextureFormat { Width = Side, Height = Side,
            Format = RenderingDevice.DataFormat.R16G16B16A16Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.CanCopyFromBit | RenderingDevice.TextureUsageBits.CanCopyToBit };
        using var view = new RDTextureView();
        var readback = device.TextureCreate(format, view);
        return readback.IsValid ? readback : throw new InvalidOperationException("Cannot create the diffuse sky readback.");
    }

    private void ReleaseReadback()
    {
        if (!_readback.IsValid) return;
        RenderingServer.GetRenderingDevice().FreeRid(_readback);
        _readback = default;
    }

    private static void Check(Error error, string action)
    {
        if (error != Error.Ok) throw new InvalidOperationException($"Cannot {action} the diffuse sky: {error}.");
    }
}
