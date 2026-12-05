using Godot;
using System;
using System.Threading;

internal readonly record struct CloudTracePipeline(Rid Shader, Rid Pipeline)
{
    internal static CloudTracePipeline CreateCompute(RenderingDevice device, CloudShaderPrograms programs, StringName version,
        CloudPipelinePhase phase, CancellationToken closing = default)
    {
        CloudTracePipeline resources = default;
        bool transferred = false;
        try
        {
            closing.ThrowIfCancellationRequested();
            resources = new(programs.CreateShader(device, version, phase), default);
            closing.ThrowIfCancellationRequested();
            ulong start = CloudPipelineTiming.Start();
            resources = resources with { Pipeline = device.ComputePipelineCreate(resources.Shader) };
            if (!resources.Pipeline.IsValid) throw new InvalidOperationException($"Cannot create cloud compute pipeline {version}.");
            CloudPipelineTiming.End(version, phase, "compute_pipeline", start);
            closing.ThrowIfCancellationRequested();
            transferred = true;
            return resources;
        }
        finally
        {
            if (!transferred) resources.ReleaseOnRenderThread(device);
        }
    }

    internal void Release(RenderingDevice device)
    {
        if (Pipeline.IsValid) device.FreeRid(Pipeline);
        if (Shader.IsValid) device.FreeRid(Shader);
    }

    internal void ReleaseOnRenderThread(RenderingDevice device)
    {
        if (!Shader.IsValid) return;
        var resources = this;
        RenderingServer.CallOnRenderThread(Callable.From(() => resources.Release(device)));
    }
}
