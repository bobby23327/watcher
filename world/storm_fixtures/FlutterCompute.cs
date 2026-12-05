using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class FlutterCompute : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Step(Vector4 Tower, Vector4 Mast, Vector4 Quay, Vector4 Yard, Vector4 Eye, Vector4 Timing);
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice();
    private readonly uint _rows;
    private Rid _shader, _pipeline, _spans, _history, _bindings;
    private bool _disposed;
    internal Texture2Drd Positions { get; } = new();

    internal FlutterCompute(StormSpan[] spans)
    {
        _rows = (uint)spans.Length;
        var survey = MemoryMarshal.AsBytes(spans.AsSpan()).ToArray();
        var program = GD.Load<RDShaderFile>("res://world/storm_fixtures/rig_flutter.glsl")
            ?? throw new InvalidOperationException("Import the fixture flutter compute shader.");
        RenderingServer.CallOnRenderThread(Callable.From(() => Prepare(program, survey)));
    }

    private void Prepare(RDShaderFile file, byte[] data)
    {
        using var spirv = file.GetSpirV();
        _shader = Require(_device.ShaderCreateFromSpirV(spirv));
        _pipeline = Require(_device.ComputePipelineCreate(_shader));
        _spans = Require(_device.StorageBufferCreate((uint)data.Length, data));
        using var format = new RDTextureFormat { Width = 32, Height = 2 * _rows, Format = RenderingDevice.DataFormat.R32G32B32A32Sfloat,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanCopyFromBit };
        using var view = new RDTextureView();
        _history = Require(_device.TextureCreate(format, view));
        Positions.TextureRdRid = _history;
        using var span = new RDUniform { Binding = 0, UniformType = RenderingDevice.UniformType.StorageBuffer };
        span.AddId(_spans);
        using var image = new RDUniform { Binding = 1, UniformType = RenderingDevice.UniformType.Image };
        image.AddId(_history);
        var uniforms = new Godot.Collections.Array<RDUniform> { span, image };
        using var storage = (Godot.Collections.Array)uniforms;
        _bindings = Require(_device.UniformSetCreate(uniforms, _shader, 0));
    }

    private static Rid Require(Rid rid) => rid.IsValid ? rid : throw new InvalidOperationException("Invalid flutter GPU resource.");

    internal void Advance(Step step)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RenderingServer.CallOnRenderThread(Callable.From(() => Dispatch(step)));
    }

    private void Dispatch(Step step)
    {
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref step, 1));
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        _device.ComputeListBindUniformSet(list, _bindings, 0);
        _device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _device.ComputeListDispatch(list, _rows, 1, 1);
        _device.ComputeListEnd();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RenderingServer.CallOnRenderThread(Callable.From(Release));
    }

    private void Release()
    {
        Positions.TextureRdRid = default;
        Positions.Dispose();
        Free(ref _bindings);
        Free(ref _history);
        Free(ref _spans);
        Free(ref _pipeline);
        Free(ref _shader);
    }

    private void Free(ref Rid rid)
    {
        if (rid.IsValid) _device.FreeRid(rid);
        rid = default;
    }
}
