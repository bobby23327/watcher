using Godot;
using System;
using System.Runtime.InteropServices;

[Tool]
public partial class ShoreSprayResolveEffect : CompositorEffect
{
    internal const string BeginMarker = "ShoreSprayResolveBegin", EndMarker = "ShoreSprayResolveEnd";
    internal static volatile bool MeasureGpu = false;
    private const string ShaderRoot = "res://world/weather/shore_impact/";
    private const double ContactFadeMeters = 0.26;
    private readonly RDShaderFile _captureProgram = GD.Load<RDShaderFile>(ShaderRoot + "shore_spray_capture.glsl");
    private readonly RDShaderFile _resolveProgram = GD.Load<RDShaderFile>(ShaderRoot + "shore_spray_resolve.glsl");
    private RenderingDevice _device;
    private ShoreSprayCompute _capture, _captureMist, _resolve, _resolveMsaa;
    private Rid _color, _depth, _linear, _nearest;
    private Vector2I _extent;
    private Transform3D _sourceCamera;
    private int? _sourceFrame;
    private bool _released;
    internal Rid Target { get; set; }
    internal volatile CoastalMistVolume.Capture Mist;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct MistPath(Projection GridFromClip, Vector4 GridMetersAndWater, Vector4 SkyFill);

    public ShoreSprayResolveEffect()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
        AccessResolvedColor = true;
        AccessResolvedDepth = false;
    }

    internal void ResetSource() => RenderingServer.CallOnRenderThread(Callable.From(() => { _sourceFrame = null; }));
    internal void ReleaseCaptureOnRenderThread() => RenderingServer.CallOnRenderThread(Callable.From(FreeImages));
    internal void ReleaseOnRenderThread() => RenderingServer.CallOnRenderThread(Callable.From(Release));

    internal void Capture(RenderData data)
    {
        if (_released) return;
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        Vector2I size = buffers.GetInternalSize();
        if (size.X < 1 || size.Y < 1 || buffers.GetViewCount() != 1) return;
        EnsureDevice();
        if (size != _extent) Resize(size);
        // Scene buffers are only owned by the viewport during its render. The main view samples our private HDR/depth pair.
        var images = new ShoreSprayCompute.Images(buffers.GetColorLayer(0, false), buffers.GetDepthLayer(0, false), _color, _depth);
        var camera = data.GetRenderSceneData();
        CaptureSpray(size, images, camera, Mist);
        _sourceFrame = Engine.GetFramesDrawn();
        _sourceCamera = camera.GetCamTransform();
    }

    private void CaptureSpray(Vector2I size, ShoreSprayCompute.Images images, RenderSceneData camera, CoastalMistVolume.Capture field)
    {
        if (field == null || !GodotObject.IsInstanceValid(field.Density) || !field.Density.TextureRdRid.IsValid)
        {
            _capture.Dispatch(size, images, default);
            return;
        }
        _captureMist ??= new ShoreSprayCompute(_device, _captureProgram, ShoreSprayCompute.Pass.CaptureMist, _linear);
        var clip = new Projection(field.GridFromWorld * camera.GetCamTransform()) * camera.GetViewProjection(0).Inverse();
        var span = CoastalMistGpu.SizeMeters;
        var sky = field.SkyFill;
        var path = new MistPath(clip, new Vector4(span.X, span.Y, span.Z, field.WaterHeight01),
            new Vector4(sky.X, sky.Y, sky.Z, 0));
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref path, 1));
        _captureMist.Dispatch(size, images with { Optional = field.Density.TextureRdRid }, bytes);
    }

    public override void _RenderCallback(int stage, RenderData data)
    {
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        if (_sourceFrame != Engine.GetFramesDrawn() || buffers.GetRenderTarget() != Target || buffers.GetViewCount() != 1) return;
        var camera = data.GetRenderSceneData();
        if (!_sourceCamera.IsEqualApprox(camera.GetCamTransform())) return;
        Vector2I size = buffers.GetInternalSize();
        Vector2I mismatch = (_extent * 2 - size).Abs();
        if (mismatch.X > 1 || mismatch.Y > 1) return;
        var samples = buffers.GetTextureSamples();
        bool msaa = samples != RenderingDevice.TextureSamples.Samples1;
        var images = new ShoreSprayCompute.Images(_color, _depth, buffers.GetDepthLayer(0, msaa), buffers.GetColorLayer(0, false),
            msaa ? buffers.GetColorLayer(0, true) : default);
        Vector4 depth = DepthParameters(camera.GetCamProjection(), samples);
        bool measure = MeasureGpu;
        if (measure) _device.CaptureTimestamp(BeginMarker);
        (msaa ? _resolveMsaa : _resolve).Dispatch(size, images, MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref depth, 1)));
        if (measure) _device.CaptureTimestamp(EndMarker);
    }

    private static Vector4 DepthParameters(Projection projection, RenderingDevice.TextureSamples samples)
    {
        var inverse = projection.Inverse();
        double determinant = (double)inverse.Z.Z * inverse.W.W - (double)inverse.W.Z * inverse.Z.W;
        if (!(determinant > 0)) throw new InvalidOperationException("Shore spray needs a reverse-Z camera projection.");
        return new(inverse.Z.W, inverse.W.W, (float)(ContactFadeMeters / determinant), 1 << (int)samples);
    }

    private void EnsureDevice()
    {
        if (_device != null) return;
        _device = RenderingServer.GetRenderingDevice() ?? throw new InvalidOperationException("Shore spray needs Forward+.");
        _linear = MakeSampler(RenderingDevice.SamplerFilter.Linear);
        _nearest = MakeSampler(RenderingDevice.SamplerFilter.Nearest);
        _capture = new ShoreSprayCompute(_device, _captureProgram, ShoreSprayCompute.Pass.Capture, _nearest);
        _resolve = new ShoreSprayCompute(_device, _resolveProgram, ShoreSprayCompute.Pass.Resolve, _linear);
        _resolveMsaa = new ShoreSprayCompute(_device, _resolveProgram, ShoreSprayCompute.Pass.ResolveMsaa, _linear);
    }

    private Rid MakeSampler(RenderingDevice.SamplerFilter filter)
    {
        using var state = new RDSamplerState { MinFilter = filter, MagFilter = filter,
            RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge, RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge };
        return ShoreSprayCompute.Require(_device.SamplerCreate(state), "shore spray sampler");
    }

    private void Resize(Vector2I size)
    {
        FreeImages();
        _color = Image(size, RenderingDevice.DataFormat.R16G16B16A16Sfloat);
        _depth = Image(size, RenderingDevice.DataFormat.R32Sfloat);
        _extent = size;
    }

    private Rid Image(Vector2I size, RenderingDevice.DataFormat format)
    {
        using var layout = new RDTextureFormat { Width = (uint)size.X, Height = (uint)size.Y, Format = format,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.StorageBit };
        using var view = new RDTextureView();
        return ShoreSprayCompute.Require(_device.TextureCreate(layout, view), $"shore spray {format}");
    }

    private void FreeImages()
    {
        if (_color.IsValid) _device.FreeRid(_color);
        if (_depth.IsValid) _device.FreeRid(_depth);
        _color = _depth = default;
        _sourceFrame = null;
        _extent = default;
    }

    private void Release()
    {
        _released = true;
        _sourceFrame = null;
        if (_device == null) return;
        _capture?.Dispose();
        _captureMist?.Dispose();
        _resolve?.Dispose();
        _resolveMsaa?.Dispose();
        FreeImages();
        _device.FreeRid(_linear);
        _device.FreeRid(_nearest);
        _device = null;
    }
}
