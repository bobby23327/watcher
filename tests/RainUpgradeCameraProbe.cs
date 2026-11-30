using Godot;
using System;
using System.IO;
using System.Threading;

public partial class RainUpgradeCameraProbe : CompositorEffect
{
    private const int RgbaHalfPixelBytes = sizeof(ushort) * 4;
    private static readonly StringName Context = "rain_upgrade_replay", Snapshot = "hdr_snapshot";
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice();
    private sealed record Frame(Vector2I Size, byte[] Pixels);
    private Frame _frame;
    private int _armed;
    private string _timingToken;
    private Rid _copyShader, _copyPipeline;

    public RainUpgradeCameraProbe()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
    }

    internal void Mark(string token)
    {
        if (Interlocked.CompareExchange(ref _timingToken, token, null) != null)
            throw new InvalidOperationException("The replay camera did not draw the preceding timing frame.");
    }

    internal void Arm()
    {
        if (Volatile.Read(ref _frame) != null || Interlocked.Exchange(ref _armed, 1) != 0)
            throw new InvalidOperationException("Resolve the previous linear HDR capture first.");
    }

    public override void _RenderCallback(int stage, RenderData data)
    {
        if (Interlocked.Exchange(ref _timingToken, null) is { } token) _device.CaptureTimestamp(token);
        if (Interlocked.Exchange(ref _armed, 0) == 0) return;
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        var size = buffers.GetInternalSize();
        Rid source = buffers.GetColorLayer(0, false);
        using var format = _device.TextureGetFormat(source);
        if (format.Format != RenderingDevice.DataFormat.R16G16B16A16Sfloat)
            throw new InvalidOperationException($"Expected a linear RGBA half-float scene, observed {format.Format}.");
        var pixels = _device.TextureGetData(CopyForReadback(buffers, source, size), 0);
        if (pixels.Length != size.X * size.Y * RgbaHalfPixelBytes)
            throw new InvalidOperationException("The resolved HDR scene did not return a complete frame.");
        Volatile.Write(ref _frame, new Frame(size, pixels));
    }

    private Rid CopyForReadback(RenderSceneBuffersRD buffers, Rid source, Vector2I size)
    {
        PrepareCopy();
        const RenderingDevice.TextureUsageBits usage = RenderingDevice.TextureUsageBits.StorageBit |
            RenderingDevice.TextureUsageBits.CanCopyFromBit;
        // The resolved compositor input is a storage image and does not permit CPU readback.
        var snapshot = buffers.HasTexture(Context, Snapshot) ? buffers.GetTexture(Context, Snapshot) :
            buffers.CreateTexture(Context, Snapshot, RenderingDevice.DataFormat.R16G16B16A16Sfloat, (uint)usage,
                RenderingDevice.TextureSamples.Samples1, size, 1, 1, false, false);
        using var input = ImageBinding(0, source);
        using var output = ImageBinding(1, snapshot);
        var bindings = UniformSetCacheRD.GetCache(_copyShader, 0, [input, output]);
        if (!bindings.IsValid) throw new InvalidOperationException("Failed to bind the linear HDR snapshot.");
        const int Group = OilPaintEffect.LocalSize;
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _copyPipeline);
        _device.ComputeListBindUniformSet(list, bindings, 0);
        _device.ComputeListDispatch(list, (uint)((size.X + Group - 1) / Group), (uint)((size.Y + Group - 1) / Group), 1);
        _device.ComputeListEnd();
        return snapshot;
    }

    private void PrepareCopy()
    {
        if (_copyPipeline.IsValid) return;
        using var code = OilPaintEffect.Copy.GetSpirV();
        _copyShader = _device.ShaderCreateFromSpirV(code);
        if (!_copyShader.IsValid) throw new InvalidOperationException("Failed to load the scene copy shader.");
        _copyPipeline = _device.ComputePipelineCreate(_copyShader);
        if (!_copyPipeline.IsValid) throw new InvalidOperationException("Failed to create the linear HDR copy pipeline.");
    }

    private static RDUniform ImageBinding(int slot, Rid texture)
    {
        var uniform = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = slot };
        uniform.AddId(texture);
        return uniform;
    }

    internal void Save(string path)
    {
        var frame = Interlocked.Exchange(ref _frame, null) ??
            throw new InvalidOperationException("The camera's pre-tonemap HDR capture was not drawn.");
        using var image = Image.CreateFromData(frame.Size.X, frame.Size.Y, false, Image.Format.Rgbah, frame.Pixels);
        if (image.SaveExr(path) != Error.Ok) throw new IOException($"Could not save {path}.");
    }

    internal void Release() => RenderingServer.CallOnRenderThread(Callable.From(() =>
    {
        if (_copyPipeline.IsValid) _device.FreeRid(_copyPipeline);
        if (_copyShader.IsValid) _device.FreeRid(_copyShader);
        _copyPipeline = _copyShader = default;
    }));
}
