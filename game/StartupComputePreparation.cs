using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public partial class StartupComputePreparation : RefCounted
{
    private static readonly object Gate = new();
    private static StartupComputePreparation _active;
    private static readonly string[] CoastalKernels =
        [CoastalImpactGpu.ImpactShaderPath, CoastalImpactGpu.AlignmentShaderPath, CoastalCrestSelection.ShaderPath];
    private readonly Dictionary<string, (Rid Shader, Rid Pipeline)> _ready = new();
    private readonly CancellationTokenSource _closing = new();
    private RenderingDevice _device;
    private Task _worker;
    private int _completed;
    private bool _closed;

    internal void Begin(RenderingDevice device)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (_worker != null) throw new InvalidOperationException("Startup pipelines are already being prepared.");
        _device = device ?? throw new ArgumentNullException(nameof(device));
        bool trace = Array.IndexOf(OS.GetCmdlineUserArgs(), "--render-stages") >= 0;
        var closing = _closing.Token;
        _worker = Task.Run(() => Prepare(trace, closing), closing);
    }

    internal int CompletedCount => Volatile.Read(ref _completed);
    internal static int TotalCount => CoastalKernels.Length;

    internal bool IsReady()
    {
        if (_worker == null) throw new InvalidOperationException("Start compute preparation before polling it.");
        if (!_worker.IsCompleted) return false;
        _worker.GetAwaiter().GetResult();
        return true;
    }

    internal void Activate()
    {
        if (!IsReady()) throw new InvalidOperationException("Coastal pipelines are still preparing.");
        lock (Gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (_active != null) throw new InvalidOperationException("Startup pipelines already have an active owner.");
            _active = this;
        }
    }

    private void Prepare(bool trace, CancellationToken closing)
    {
        bool prepared = false;
        try
        {
            foreach (string path in CoastalKernels) PrepareOne(path, trace, closing);
            closing.ThrowIfCancellationRequested();
            prepared = true;
        }
        finally
        {
            if (!prepared) ReleaseUnclaimed();
        }
    }

    private static (Rid Shader, Rid Pipeline) CompileFile(RenderingDevice device, string path)
    {
        var source = GD.Load<RDShaderFile>(path) ?? throw new InvalidOperationException($"Missing {path}.");
        using var spirv = source.GetSpirV();
        return CompileKernel(device, spirv, path);
    }

    internal static (Rid Shader, Rid Pipeline) TakeOrCompile(RenderingDevice device, string path) =>
        TryTake(device, path, out var kernel) ? kernel : CompileFile(device, path);

    private void PrepareOne(string path, bool trace, CancellationToken closing)
    {
        closing.ThrowIfCancellationRequested();
        ulong start = Time.GetTicksMsec();
        var kernel = CompileFile(_device, path);
        bool owned = false;
        try
        {
            closing.ThrowIfCancellationRequested();
            _ready.Add(path, kernel);
            owned = true;
        }
        finally
        {
            if (!owned) Release(_device, kernel.Shader, kernel.Pipeline);
        }
        Interlocked.Increment(ref _completed);
        if (trace) GD.Print($"Startup compute={path} engine_ms={Time.GetTicksMsec()} duration_ms={Time.GetTicksMsec() - start}");
    }

    private static (Rid Shader, Rid Pipeline) CompileKernel(RenderingDevice device, RDShaderSpirV spirv, string name)
    {
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"{name}: {error}");
        var shader = device.ShaderCreateFromSpirV(spirv);
        if (!shader.IsValid) throw new InvalidOperationException($"Cannot create startup shader {name}.");
        Rid pipeline = default;
        try
        {
            pipeline = device.ComputePipelineCreate(shader);
            if (!pipeline.IsValid) throw new InvalidOperationException($"Cannot create startup compute pipeline {name}.");
            return (shader, pipeline);
        }
        finally
        {
            if (!pipeline.IsValid) Release(device, shader, default);
        }
    }

    private static bool TryTake(RenderingDevice device, string key, out (Rid Shader, Rid Pipeline) kernel)
    {
        lock (Gate)
        {
            if (_active != null && _active._device == device) return _active._ready.Remove(key, out kernel);
            kernel = default;
            return false;
        }
    }

    internal void Close()
    {
        lock (Gate)
        {
            if (_closed) return;
            _closed = true;
            if (_active == this) _active = null;
        }
        _closing.Cancel();
        try
        {
            // The driver must finish its current compilation before the engine destroys the device.
            _worker?.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (Exception failure) when (_worker?.IsFaulted == true)
        {
            GD.PushError($"Startup compute preparation ended with an error: {failure}");
        }
        finally
        {
            ReleaseUnclaimed();
            _closing.Dispose();
        }
    }

    private void ReleaseUnclaimed()
    {
        foreach (var kernel in _ready.Values) Release(_device, kernel.Shader, kernel.Pipeline);
        _ready.Clear();
    }

    private static void Release(RenderingDevice device, Rid shader, Rid pipeline) =>
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            if (pipeline.IsValid) device.FreeRid(pipeline);
            device.FreeRid(shader);
        }));
}
