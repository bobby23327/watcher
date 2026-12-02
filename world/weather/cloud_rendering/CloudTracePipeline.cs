using Godot;
using System;
using System.Threading;

internal readonly record struct CloudTracePipeline(Rid Shader, Rid Pipeline)
{
    internal static CloudTracePipeline Create(RenderingDevice device, CloudShaderPrograms programs, bool msaa,
        bool compact, CloudPipelinePhase phase, CancellationToken closing = default)
    {
        closing.ThrowIfCancellationRequested();
        Rid shader = programs.CreateShader(device, trace: true, msaa, compact, phase);
        Rid pipeline = default;
        try
        {
            closing.ThrowIfCancellationRequested();
            var version = CloudShaderPrograms.Version(trace: true, msaa, compact);
            ulong start = CloudPipelineTiming.Start();
            pipeline = device.ComputePipelineCreate(shader);
            if (!pipeline.IsValid) throw new InvalidOperationException($"Cannot create cloud trace pipeline {version}.");
            CloudPipelineTiming.End(version, phase, "compute_pipeline", start);
            return new(shader, pipeline);
        }
        finally
        {
            if (!pipeline.IsValid) ReleaseShader(device, shader);
        }
    }

    internal static void ReleaseShader(RenderingDevice device, Rid shader) =>
        RenderingServer.CallOnRenderThread(Callable.From(() => device.FreeRid(shader)));
}
