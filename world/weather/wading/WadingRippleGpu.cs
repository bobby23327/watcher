using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class WadingRippleGpu : IDisposable
{
    internal const int Resolution = 256;
    private const int WorkgroupWidth = 8;
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Step(Vector2I Origin, Vector2I LastOrigin, Vector2 Player, Vector2 Drive,
        float Seconds, float CellMeters, float Gravity, int HasHistory, Vector4 Pressure);
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice()
        ?? throw new InvalidOperationException("Wading ripples require Forward+.");
    private readonly Rid[] _images = new Rid[2], _bindings = new Rid[2];
    private readonly Texture2Drd[] _textures = { new(), new() };
    private Rid _shader, _pipeline, _background, _sampler;
    private int _nextSlot;
    private WadingBackground _uploadedWater;
    private Vector2I _lastOrigin;
    private bool _hasHistory;
    internal bool MeasureDispatch { get; set; }

    internal WadingRippleGpu()
    {
        var program = GD.Load<RDShaderFile>("res://world/weather/wading/ripple_step.glsl")
            ?? throw new InvalidOperationException("Import the wading ripple compute shader.");
        RenderingServer.CallOnRenderThread(Callable.From(() => Initialize(program)));
    }

    private void Initialize(RDShaderFile program)
    {
        using var spirv = program.GetSpirV();
        _shader = Require(_device.ShaderCreateFromSpirV(spirv), "shader");
        _pipeline = Require(_device.ComputePipelineCreate(_shader), "pipeline");
        using var view = new RDTextureView();
        using var state = new RDTextureFormat { Width = Resolution, Height = Resolution,
            Format = RenderingDevice.DataFormat.R16G16B16A16Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit
                | RenderingDevice.TextureUsageBits.CanCopyFromBit };
        using var field = new RDTextureFormat { Width = WadingBackground.Side, Height = WadingBackground.Side,
            Format = RenderingDevice.DataFormat.R32G32B32A32Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit };
        _background = Require(_device.TextureCreate(field, view), "background texture");
        _uploadedWater = null;
        using var filter = new RDSamplerState { MinFilter = RenderingDevice.SamplerFilter.Linear,
            MagFilter = RenderingDevice.SamplerFilter.Linear, RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge,
            RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge };
        _sampler = Require(_device.SamplerCreate(filter), "background sampler");
        for (int slot = 0; slot < _images.Length; slot++)
        {
            _images[slot] = Require(_device.TextureCreate(state, view), "perturbation texture");
            _textures[slot].TextureRdRid = _images[slot];
        }
        for (int slot = 0; slot < _bindings.Length; slot++) _bindings[slot] = Bind(slot);
    }

    private static Rid Require(Rid value, string kind) => value.IsValid ? value
        : throw new InvalidOperationException($"Failed to create wading ripple {kind}.");

    private Rid Bind(int output)
    {
        using var previous = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = 0 };
        using var next = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = 1 };
        using var water = new RDUniform { UniformType = RenderingDevice.UniformType.SamplerWithTexture, Binding = 2 };
        previous.AddId(_images[1 - output]);
        next.AddId(_images[output]);
        water.AddId(_sampler);
        water.AddId(_background);
        var bindings = new Godot.Collections.Array<RDUniform> { previous, next, water };
        using var storage = (Godot.Collections.Array)bindings;
        return Require(_device.UniformSetCreate(bindings, _shader, 0), "state binding");
    }

    internal void ResetHistory() => _hasHistory = false;

    internal Texture2Drd Advance(WadingBackground water, Vector2 player, Vector2 drive, int ticks, float pressure = 0)
    {
        if (ticks is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(ticks));
        int start = _nextSlot, count = checked(ticks * water.Substeps);
        bool timed = MeasureDispatch;
        var first = new Step(water.Origin, _lastOrigin, player, drive, WadingBackground.TickSeconds / water.Substeps,
            PlayerWadingRipples.CellMeters, FiniteDepthWave.Gravity, _hasHistory ? 1 : 0, new(pressure, 0, 0, 0));
        _nextSlot = (start + count) % _images.Length;
        _lastOrigin = water.Origin;
        _hasHistory = true;
        RenderingServer.CallOnRenderThread(Callable.From(() => Solve(water, first, count, start, timed)));
        return _textures[1 - _nextSlot];
    }

    private void Solve(WadingBackground water, Step first, int count, int start, bool timed)
    {
        if (timed) _device.CaptureTimestamp("wading.solve.begin");
        UploadBackground(water);
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        var step = first;
        for (int i = 0; i < count; i++)
        {
            if (i > 0) _device.ComputeListAddBarrier(list);
            Dispatch(list, (start + i) % _images.Length, step);
            step = first with { LastOrigin = first.Origin, HasHistory = 1, Pressure = Vector4.Zero };
        }
        _device.ComputeListEnd();
        if (timed) _device.CaptureTimestamp("wading.solve.end");
    }

    private void UploadBackground(WadingBackground water)
    {
        if (ReferenceEquals(_uploadedWater, water)) return;
        var result = _device.TextureUpdate(_background, 0, water.Pixels);
        if (result != Error.Ok) throw new InvalidOperationException($"Cannot upload wading water columns: {result}.");
        _uploadedWater = water;
    }

    private void Dispatch(long list, int slot, Step step)
    {
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref step, 1));
        _device.ComputeListBindUniformSet(list, _bindings[slot], 0);
        _device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _device.ComputeListDispatch(list, Resolution / WorkgroupWidth, Resolution / WorkgroupWidth, 1);
    }

    public void Dispose() => RenderingServer.CallOnRenderThread(Callable.From(Release));

    private void Release()
    {
        foreach (var texture in _textures)
        {
            texture.TextureRdRid = default;
            texture.Dispose();
        }
        foreach (var binding in _bindings) if (binding.IsValid) _device.FreeRid(binding);
        foreach (var image in _images) if (image.IsValid) _device.FreeRid(image);
        if (_sampler.IsValid) _device.FreeRid(_sampler);
        if (_background.IsValid) _device.FreeRid(_background);
        if (_pipeline.IsValid) _device.FreeRid(_pipeline);
        if (_shader.IsValid) _device.FreeRid(_shader);
    }
}
