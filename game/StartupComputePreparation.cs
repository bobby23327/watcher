using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public partial class StartupComputePreparation : RefCounted
{
    private static readonly object Gate = new();
    private static StartupComputePreparation _active;
    private const int CloudVariants = 2;
    private static readonly string[] CoastalKernels =
        [CoastalImpactGpu.ImpactShaderPath, CoastalImpactGpu.AlignmentShaderPath, CoastalCrestSelection.ShaderPath];
    private readonly Dictionary<string, (Rid Shader, Rid Pipeline)> _ready = new();
    private readonly CancellationTokenSource _closing = new();
    private RenderingDevice _device;
    private Task _worker;
    private int _completed;

    public bool Begin()
    {
        if (_worker != null) throw new InvalidOperationException("Startup pipelines are already being prepared.");
        if (RenderingServer.GetCurrentRenderingDriverName() != "d3d12") return false;
        _device = RenderingServer.GetRenderingDevice();
        if (_device == null) return false;
        var source = new CloudShaderSource();
        bool trace = Array.IndexOf(OS.GetCmdlineUserArgs(), "--render-stages") >= 0;
        _worker = Task.Run(() => Prepare(source, trace, _closing.Token));
        return true;
    }

    public int CompletedCount() => Volatile.Read(ref _completed);
    public int TotalCount() => CoastalKernels.Length + CloudVariants;

    public Error Status()
    {
        if (!_worker.IsCompleted) return Error.Busy;
        if (_worker.IsCompletedSuccessfully) return Error.Ok;
        GD.PushError($"Startup compute preparation failed: {_worker.Exception?.GetBaseException()}");
        return Error.CantCreate;
    }

    public void Activate()
    {
        _worker.GetAwaiter().GetResult();
        lock (Gate)
        {
            if (_active != null) throw new InvalidOperationException("Startup pipelines already have an active owner.");
            _active = this;
        }
    }

    private void Prepare(CloudShaderSource source, bool trace, CancellationToken closing)
    {
        foreach (string path in CoastalKernels) PrepareOne(path, () => CompileFile(_device, path), trace, closing);
        foreach (bool msaa in new[] { true, false })
            PrepareOne(CloudKey(msaa), () => CloudRenderGpu.CompileTrace(_device, source, msaa), trace, closing);
    }

    private static (Rid Shader, Rid Pipeline) CompileFile(RenderingDevice device, string path)
    {
        var source = GD.Load<RDShaderFile>(path) ?? throw new InvalidOperationException($"Missing {path}.");
        using var spirv = source.GetSpirV();
        return CompileKernel(device, spirv, path);
    }

    internal static (Rid Shader, Rid Pipeline) TakeOrCompile(RenderingDevice device, string path) =>
        TryTake(path, out var kernel) ? kernel : CompileFile(device, path);

    private void PrepareOne(string name, Func<(Rid Shader, Rid Pipeline)> compile, bool trace, CancellationToken closing)
    {
        closing.ThrowIfCancellationRequested();
        ulong start = Time.GetTicksMsec();
        _ready.Add(name, compile());
        Interlocked.Increment(ref _completed);
        if (trace) GD.Print($"Startup compute={name} engine_ms={Time.GetTicksMsec()} duration_ms={Time.GetTicksMsec() - start}");
    }

    internal static (Rid Shader, Rid Pipeline) CompileKernel(RenderingDevice device, RDShaderSpirV spirv, string name)
    {
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"{name}: {error}");
        var shader = device.ShaderCreateFromSpirV(spirv);
        if (!shader.IsValid) throw new InvalidOperationException($"Cannot create startup shader {name}.");
        var pipeline = device.ComputePipelineCreate(shader);
        if (pipeline.IsValid) return (shader, pipeline);
        ReleaseShader(device, shader);
        throw new InvalidOperationException($"Cannot create startup compute pipeline {name}.");
    }

    internal static bool TryTakeCloud(bool msaa, out (Rid Shader, Rid Pipeline) kernel) => TryTake(CloudKey(msaa), out kernel);

    private static string CloudKey(bool msaa) => msaa ? "cloud_trace_msaa" : "cloud_trace";

    private static bool TryTake(string key, out (Rid Shader, Rid Pipeline) kernel)
    {
        lock (Gate)
        {
            if (_active != null) return _active._ready.Remove(key, out kernel);
            kernel = default;
            return false;
        }
    }

    public void Close()
    {
        lock (Gate)
            if (_active == this) _active = null;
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
            foreach (var kernel in _ready.Values) ReleaseShader(_device, kernel.Shader);
            _ready.Clear();
            _closing.Dispose();
        }
    }

    private static void ReleaseShader(RenderingDevice device, Rid shader) =>
        RenderingServer.CallOnRenderThread(Callable.From(() => device.FreeRid(shader)));
}
