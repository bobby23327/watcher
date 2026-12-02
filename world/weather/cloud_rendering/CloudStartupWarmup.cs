using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public partial class CloudStartupWarmup : Node
{
    private static readonly object Gate = new();
    private static CloudStartupWarmup _active;
    private readonly List<Preparation> _preparations = new();
    private readonly CancellationTokenSource _closing = new();
    private RenderingDevice _device;
    private string _fingerprint;
    private Error _status = Error.Busy;

    private sealed class Preparation(StringName version, Task<CloudTracePipeline> job)
    {
        internal readonly StringName Version = version;
        internal readonly Task<CloudTracePipeline> Job = job;
        internal bool Taken;
    }

    public override void _Ready()
    {
        try
        {
            _device = RenderingServer.GetRenderingDevice();
            if (_device != null && RenderingServer.GetCurrentRenderingMethod() == "forward_plus") Begin();
            _status = Error.Ok;
        }
        catch (Exception failure) { ReportFailure(failure); }
    }

    public Error GetStatus()
    {
        if (_status != Error.Ok) return _status;
        bool pending = false;
        foreach (var preparation in _preparations)
        {
            if (!preparation.Job.IsCompleted) pending = true;
            else if (!preparation.Job.IsCompletedSuccessfully)
                return ReportFailure(preparation.Job.Exception?.GetBaseException()
                    ?? new OperationCanceledException($"Preparation of cloud {preparation.Version} was canceled."));
        }
        return pending ? Error.Busy : Error.Ok;
    }

    private void Begin()
    {
        var programs = CloudShaderPrograms.Load(new CloudShaderSource());
        bool compact = CloudRenderGpu.SupportsCompactHistory(_device);
        lock (Gate)
        {
            if (_active != null) throw new InvalidOperationException("Cloud startup warmup is already active.");
            _fingerprint = programs.Fingerprint;
            // The player's MSAA setting can differ from the planar reflection's single-sampled depth.
            BeginVariant(programs, msaa: true, compact);
            BeginVariant(programs, msaa: false, compact);
            _active = this;
        }
    }

    private void BeginVariant(CloudShaderPrograms programs, bool msaa, bool compact)
    {
        var closing = _closing.Token;
        var job = Task.Run(() => CloudTracePipeline.Create(_device, programs, msaa, compact, CloudPipelinePhase.Loading, closing), closing);
        _preparations.Add(new(CloudShaderPrograms.Version(trace: true, msaa, compact), job));
    }

    internal static bool TryTake(StringName version, string fingerprint, out CloudTracePipeline pipeline)
    {
        lock (Gate)
        {
            var preparation = _active?._fingerprint == fingerprint
                ? _active._preparations.Find(item => item.Version == version) : null;
            if (preparation == null || preparation.Taken)
            {
                pipeline = default;
                return false;
            }
            if (!preparation.Job.IsCompleted)
                throw new InvalidOperationException($"Cloud {version} was requested before startup preparation finished.");
            pipeline = preparation.Job.GetAwaiter().GetResult();
            preparation.Taken = true;
            return true;
        }
    }

    public override void _ExitTree()
    {
        lock (Gate)
            if (_active == this) _active = null;
        _closing.Cancel();
        foreach (var preparation in _preparations) Finish(preparation);
        _closing.Dispose();
    }

    private void Finish(Preparation preparation)
    {
        try
        {
            // Driver calls already in progress must finish before Godot destroys the device.
            var pipeline = preparation.Job.GetAwaiter().GetResult();
            if (!preparation.Taken) CloudTracePipeline.ReleaseShader(_device, pipeline.Shader);
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
        catch (Exception failure)
        {
            if (_status != Error.CantCreate) ReportFailure(failure);
        }
    }

    private Error ReportFailure(Exception failure)
    {
        GD.PushError($"Cloud startup warmup failed: {failure}");
        return _status = Error.CantCreate;
    }
}
