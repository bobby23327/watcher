using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class WadingRippleGpu : IDisposable
{
    internal const int Resolution = 256;
    private const int HistorySlots = 3, WorkgroupWidth = 8;
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Step(Vector2I Origin, Vector2I LastOrigin, Vector2I OlderOrigin,
        int HistorySteps, float CellMeters, Vector2 Player, Vector2 Drive);
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice()
        ?? throw new InvalidOperationException("Wading ripples require Forward+.");
    private readonly Rid[] _images = new Rid[HistorySlots], _bindings = new Rid[HistorySlots];
    private readonly Texture2Drd[] _textures = { new(), new(), new() };
    private Rid _shader, _pipeline;
    private int _nextSlot;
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
        using var format = new RDTextureFormat { Width = Resolution, Height = Resolution,
            Format = RenderingDevice.DataFormat.R16Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit
                | RenderingDevice.TextureUsageBits.CanCopyFromBit };
        using var view = new RDTextureView();
        for (int slot = 0; slot < HistorySlots; slot++)
        {
            _images[slot] = Require(_device.TextureCreate(format, view), "R16F texture");
            _textures[slot].TextureRdRid = _images[slot];
        }
        for (int slot = 0; slot < HistorySlots; slot++) _bindings[slot] = Bind(slot);
    }

    private static Rid Require(Rid value, string kind) => value.IsValid ? value
        : throw new InvalidOperationException($"Failed to create wading ripple {kind}.");

    private Rid Bind(int output)
    {
        var bindings = new Godot.Collections.Array<RDUniform>();
        using var storage = (Godot.Collections.Array)bindings;
        for (int index = 0; index < HistorySlots; index++)
        {
            var uniform = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = index };
            uniform.AddId(_images[(output + index + 1) % HistorySlots]);
            bindings.Add(uniform);
        }
        var set = _device.UniformSetCreate(bindings, _shader, 0);
        foreach (var uniform in bindings) uniform.Dispose();
        return Require(set, "history binding");
    }

    internal Texture2Drd Advance(Step first, Step second, int count)
    {
        if (count is < 1 or > 2) throw new ArgumentOutOfRangeException(nameof(count));
        int start = _nextSlot;
        bool timed = MeasureDispatch;
        _nextSlot = (start + count) % HistorySlots;
        RenderingServer.CallOnRenderThread(Callable.From(() => Solve(first, second, count, start, timed)));
        return _textures[(start + count - 1) % HistorySlots];
    }

    private void Solve(Step first, Step second, int count, int start, bool timed)
    {
        if (timed) _device.CaptureTimestamp("wading.solve.begin");
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        Dispatch(list, start, first);
        if (count == 2)
        {
            _device.ComputeListAddBarrier(list);
            Dispatch(list, (start + 1) % HistorySlots, second);
        }
        _device.ComputeListEnd();
        if (timed) _device.CaptureTimestamp("wading.solve.end");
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
        if (_pipeline.IsValid) _device.FreeRid(_pipeline);
        if (_shader.IsValid) _device.FreeRid(_shader);
    }
}
