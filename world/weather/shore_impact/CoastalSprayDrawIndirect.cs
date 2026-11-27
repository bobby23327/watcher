using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class CoastalSprayDrawIndirect : IDisposable
{
    private const int WorkgroupSize = 64;
    private const int CommandCountOffset = sizeof(uint);
    private readonly RDShaderFile _kernel = GD.Load<RDShaderFile>("res://world/weather/shore_impact/compact_spray.glsl")
        ?? throw new InvalidOperationException("Could not load coastal spray compaction.");
    private readonly RenderingDevice _device = RenderingServer.GetRenderingDevice()
        ?? throw new InvalidOperationException("Coastal indirect spray requires a rendering device.");
    private readonly Texture2Drd _history;
    private readonly Surf _owner;
    private readonly Mesh _cutout;
    private readonly Aabb _bounds;
    private Rid _multiMesh;
    private Rid _shader, _pipeline, _inputs, _cells, _commands;
    private int _count;
    private bool _disposed;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Frame(Vector4 EyeAndClock, uint Count, uint IncludeMist, float Tide, uint Padding);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Cell(Vector2 Position, Vector2 Outward, int Kind, int Padding);

    internal CoastalSprayDrawIndirect(Texture2Drd history, Surf owner, Mesh cutout, Aabb bounds)
    {
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _owner = owner;
        _cutout = cutout;
        _bounds = bounds;
        RenderingServer.CallOnRenderThread(Callable.From(Initialize));
    }

    private void Initialize()
    {
        using var spirv = _kernel.GetSpirV();
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (error.Length > 0) throw new InvalidOperationException(error);
        _shader = _device.ShaderCreateFromSpirV(spirv);
        _pipeline = _device.ComputePipelineCreate(_shader);
        if (!_pipeline.IsValid) throw new InvalidOperationException("Could not create coastal spray compaction pipeline.");
    }

    internal void Rebuild(CoastalImpactCell[] cells)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(cells);
        var candidates = Array.ConvertAll(Array.FindAll(cells, cell => cell.Kind != CoastalImpactKind.Beach),
            cell => new Cell(cell.Position, cell.Outward, (int)cell.Kind, 0));
        var mesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true, CustomAabb = _bounds };
        int capacity = checked(Math.Max(1, candidates.Length * CoastalSprayDrawCells.MaximumSheetsPerCell));
        RenderingServer.MultimeshAllocateData(mesh.GetRid(), capacity, RenderingServer.MultimeshTransformFormat.Transform3D,
            colorFormat: false, customDataFormat: true, useIndirect: true);
        // Godot creates indexed draw commands when a mesh is assigned to an already indirect MultiMesh.
        mesh.Mesh = _cutout;
        RenderingServer.CallOnRenderThread(Callable.From(() => Allocate(candidates, mesh)));
        _owner.Multimesh = mesh;
    }

    private void Allocate(Cell[] candidates, MultiMesh mesh)
    {
        ReleaseInputs();
        _count = 0;
        _multiMesh = mesh.GetRid();
        _commands = RenderingServer.MultimeshGetCommandBufferRdRid(_multiMesh);
        if (!_commands.IsValid) throw new InvalidOperationException("Missing indirect coastal spray commands.");
        ClearDrawCount();
        if (candidates.Length == 0) return;
        byte[] data = MemoryMarshal.AsBytes(candidates.AsSpan()).ToArray();
        _cells = _device.StorageBufferCreate((uint)data.Length, data);
        BindInputs(RenderingServer.MultimeshGetBufferRdRid(_multiMesh));
        _count = candidates.Length;
    }

    private void BindInputs(Rid transforms)
    {
        var inputs = new Godot.Collections.Array<RDUniform>();
        Rid[] resources = [_history.TextureRdRid, _cells, transforms, _commands];
        for (int i = 0; i < resources.Length; i++)
        {
            var input = new RDUniform { Binding = i, UniformType = i == 0 ? RenderingDevice.UniformType.Image
                : RenderingDevice.UniformType.StorageBuffer };
            input.AddId(resources[i]);
            inputs.Add(input);
        }
        _inputs = _device.UniformSetCreate(inputs, _shader, 0);
        foreach (var input in inputs) input.Dispose();
        if (!_inputs.IsValid) throw new InvalidOperationException("Could not bind indirect coastal spray buffers.");
    }

    internal void Advance(float clock, float activity, Vector3 eye, bool includeMist, float tide)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var camera = new Vector4(eye.X, eye.Y, eye.Z, clock);
        RenderingServer.CallOnRenderThread(Callable.From(() => Compact(camera, activity, includeMist, tide)));
    }

    private void Compact(Vector4 eyeAndClock, float activity, bool includeMist, float tide)
    {
        if (_count == 0) return;
        ClearDrawCount();
        if (activity <= 0) return;
        // Temporal render passes can replace Godot's transform buffer when they enable motion vectors.
        if (!_device.UniformSetIsValid(_inputs)) BindInputs(RenderingServer.MultimeshGetBufferRdRid(_multiMesh));
        var frame = new Frame(eyeAndClock, (uint)_count, includeMist ? 1u : 0u, tide, 0);
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref frame, 1));
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        _device.ComputeListBindUniformSet(list, _inputs, 0);
        _device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _device.ComputeListDispatch(list, (uint)((_count + WorkgroupSize - 1) / WorkgroupSize), 1, 1);
        _device.ComputeListEnd();
    }

    // The other words describe Godot's indexed cutout and must survive each compaction.
    private void ClearDrawCount() => _device.BufferClear(_commands, CommandCountOffset, sizeof(uint));

    private void ReleaseInputs()
    {
        if (_inputs.IsValid && _device.UniformSetIsValid(_inputs)) _device.FreeRid(_inputs);
        if (_cells.IsValid) _device.FreeRid(_cells);
        _inputs = _cells = default;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            ReleaseInputs();
            if (_pipeline.IsValid) _device.FreeRid(_pipeline);
            if (_shader.IsValid) _device.FreeRid(_shader);
        }));
    }
}
