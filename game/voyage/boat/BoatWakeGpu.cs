using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class BoatWakeGpu : IDisposable
{
    internal const int Resolution = 256;
    internal const float CellMeters = 0.5f;
    internal const float WidthMeters = Resolution * CellMeters;
    private const int WorkgroupWidth = 8;
    private const int MaximumPendingSteps = 8;
    private const RenderingDevice.DataFormat StateFormat = RenderingDevice.DataFormat.R16G16B16A16Sfloat;
    private const RenderingDevice.TextureUsageBits StateUsage = RenderingDevice.TextureUsageBits.StorageBit
        | RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanCopyFromBit;
    private const string ProgramPath = "res://game/voyage/boat/boat_wake_transport.glsl";

    internal readonly record struct Input(Vector2I Window, Vector2 Shaft, Vector2 PreviousShaft,
        Vector2 Jet, float Power, Vector2 SurfaceDrift, Vector2 BubbleDrift, float Delta);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Step(Vector2I Window, Vector2I PreviousWindow, Vector4 ShaftSweep,
        Vector4 JetPower, Vector4 Drift, float CellMeters, int HasHistory);

    private readonly record struct Dispatch(int Destination, Step Parameters);

    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice()
        ?? throw new InvalidOperationException("Boat wake transport requires Forward+.");
    private readonly Rid[] _images = new Rid[2], _sets = new Rid[2];
    private readonly Texture2Drd[] _textures = [new(), new()];
    private readonly Queue<Dispatch> _pending = new(MaximumPendingSteps);
    private readonly Callable _renderStep;
    private Rid _shader, _pipeline;
    private Vector2I _previousWindow;
    private int _nextSlot;
    private bool _hasHistory, _disposed;

    internal BoatWakeGpu()
    {
        var program = GD.Load<RDShaderFile>(ProgramPath)
            ?? throw new InvalidOperationException($"Import {ProgramPath} before sailing.");
        _renderStep = Callable.From(DispatchPending);
        RenderingServer.CallOnRenderThread(Callable.From(() => Initialize(program)));
    }

    private void Initialize(RDShaderFile program)
    {
        if (!_device.TextureIsFormatSupportedForUsage(StateFormat, StateUsage))
            throw new NotSupportedException("Boat wake transport requires writable RGBA16F textures.");
        using var spirv = program.GetSpirV();
        _shader = Require(_device.ShaderCreateFromSpirV(spirv), "shader");
        _pipeline = Require(_device.ComputePipelineCreate(_shader), "pipeline");
        using var format = new RDTextureFormat { Width = Resolution, Height = Resolution, Format = StateFormat, UsageBits = StateUsage };
        using var view = new RDTextureView();
        for (int slot = 0; slot < _images.Length; slot++)
        {
            _images[slot] = Require(_device.TextureCreate(format, view), "history texture");
            _textures[slot].TextureRdRid = _images[slot];
        }
        for (int slot = 0; slot < _images.Length; slot++) _sets[slot] = Bind(slot);
    }

    private Rid Bind(int slot)
    {
        using var source = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = 0 };
        using var destination = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = 1 };
        source.AddId(_images[1 - slot]);
        destination.AddId(_images[slot]);
        var uniforms = new Godot.Collections.Array<RDUniform> { source, destination };
        using var storage = (Godot.Collections.Array)uniforms;
        return Require(_device.UniformSetCreate(uniforms, _shader, 0), "image bindings");
    }

    private static Rid Require(Rid value, string purpose) => value.IsValid ? value
        : throw new InvalidOperationException($"Cannot create boat wake {purpose}.");

    internal bool TryAdvance(Input input, out Texture2Drd field)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_pending)
        {
            if (_pending.Count == MaximumPendingSteps)
            {
                field = null;
                return false;
            }
            var step = Encode(input);
            _pending.Enqueue(new(_nextSlot, step));
            field = _textures[_nextSlot];
        }
        _nextSlot = 1 - _nextSlot;
        _previousWindow = input.Window;
        _hasHistory = true;
        RenderingServer.CallOnRenderThread(_renderStep);
        return true;
    }

    private Step Encode(Input input) => new(input.Window, _previousWindow,
        new(input.Shaft.X, input.Shaft.Y, input.PreviousShaft.X, input.PreviousShaft.Y),
        new(input.Jet.X, input.Jet.Y, input.Power, input.Delta),
        new(input.SurfaceDrift.X, input.SurfaceDrift.Y, input.BubbleDrift.X, input.BubbleDrift.Y),
        CellMeters, _hasHistory ? 1 : 0);

    private void DispatchPending()
    {
        Dispatch command;
        lock (_pending) command = _pending.Dequeue();
        var step = command.Parameters;
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref step, 1));
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        _device.ComputeListBindUniformSet(list, _sets[command.Destination], 0);
        _device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _device.ComputeListDispatch(list, Resolution / WorkgroupWidth, Resolution / WorkgroupWidth, 1);
        _device.ComputeListEnd();
    }

    internal void ResetHistory() => _hasHistory = false;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RenderingServer.CallOnRenderThread(Callable.From(Release));
    }

    private void Release()
    {
        foreach (var texture in _textures)
        {
            texture.TextureRdRid = default;
            texture.Dispose();
        }
        foreach (var set in _sets) if (set.IsValid) _device.FreeRid(set);
        foreach (var image in _images) if (image.IsValid) _device.FreeRid(image);
        if (_pipeline.IsValid) _device.FreeRid(_pipeline);
        if (_shader.IsValid) _device.FreeRid(_shader);
    }
}
