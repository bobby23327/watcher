using Godot;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

public partial class CloudStartupWarmup : Node
{
    private enum Preparation { CloudOnly, PatrolOpening }

    private static readonly object Gate = new();
    private static CloudStartupWarmup _active;
    private readonly List<CloudPreparation> _preparations = new();
    private readonly CancellationTokenSource _closing = new();
    private RenderingDevice _device;
    private OpeningWeatherWarmup _weather;
    private StartupComputePreparation _coastal;
    private Preparation _preparation;
    private string _fingerprint;
    private Error _status = Error.Busy;

    private sealed class CloudPreparation(StringName version, Task<CloudTracePipeline> job)
    {
        internal readonly StringName Version = version;
        internal readonly Task<CloudTracePipeline> Job = job;
        internal bool Taken;
    }

    public void EnableOpeningWeatherPreparation()
    {
        if (IsInsideTree()) throw new InvalidOperationException("Select opening weather preparation before entering the scene tree.");
        _preparation = Preparation.PatrolOpening;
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
        bool pending = _weather is { Complete: false };
        try { pending |= _coastal?.IsReady() == false; }
        catch (Exception failure) { return ReportFailure(failure); }
        foreach (var preparation in _preparations)
        {
            if (!preparation.Job.IsCompleted) pending = true;
            else if (!preparation.Job.IsCompletedSuccessfully)
                return ReportFailure(preparation.Job.Exception?.GetBaseException()
                    ?? new OperationCanceledException($"Preparation of cloud {preparation.Version} was canceled."));
        }
        return pending ? Error.Busy : Error.Ok;
    }

    public int GetCompletedCount()
    {
        int count = (_coastal?.CompletedCount ?? 0) + (_weather is { Complete: true } ? 1 : 0);
        foreach (var preparation in _preparations)
            if (preparation.Job.IsCompletedSuccessfully) count++;
        return count;
    }

    public int GetTotalCount() => _preparations.Count + (_coastal == null ? 0 : StartupComputePreparation.TotalCount)
        + (_weather == null ? 0 : 1);

    public void ActivateCoastalPreparation() => _coastal?.Activate();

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
            BeginAuroraVariant(programs, msaa: true);
            BeginAuroraVariant(programs, msaa: false);
            _active = this;
        }
        if (_preparation != Preparation.PatrolOpening) return;
        bool prepareD3D12 = RenderingServer.GetCurrentRenderingDriverName() == "d3d12";
        if (prepareD3D12)
        {
            _coastal = new StartupComputePreparation();
            _coastal.Begin(_device);
        }
        _weather = OpeningWeatherWarmup.Create(prepareWeatherCanvas: prepareD3D12);
        AddChild(_weather);
    }

    private void BeginVariant(CloudShaderPrograms programs, bool msaa, bool compact)
    {
        var closing = _closing.Token;
        var job = Task.Run(() => CloudTracePipeline.Create(_device, programs, msaa, compact, CloudPipelinePhase.Loading, closing), closing);
        _preparations.Add(new(CloudShaderPrograms.Version(trace: true, msaa, compact), job));
    }

    private void BeginAuroraVariant(CloudShaderPrograms programs, bool msaa)
    {
        var closing = _closing.Token;
        var job = Task.Run(() => CloudTracePipeline.CreateAurora(_device, programs, msaa, CloudPipelinePhase.Loading, closing), closing);
        _preparations.Add(new(CloudShaderPrograms.AuroraVersion(msaa), job));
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
        _coastal?.Close();
        _coastal?.Dispose();
        _closing.Dispose();
    }

    private void Finish(CloudPreparation preparation)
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
        GD.PushError($"Opening render preparation failed: {failure}");
        return _status = Error.CantCreate;
    }
}
