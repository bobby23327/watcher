using Godot;
using System;
using System.Threading;

internal readonly record struct CloudTracePipeline(Rid Shader, Rid Pipeline)
{
    internal static CloudTracePipeline Create(RenderingDevice device, CloudShaderPrograms programs, bool msaa,
        bool compact, CloudPipelinePhase phase, CancellationToken closing = default) =>
        CreateCompute(device, programs.CreateShader(device, trace: true, msaa, compact, phase),
            CloudShaderPrograms.Version(trace: true, msaa, compact), phase, closing);

    internal static CloudTracePipeline CreateAurora(RenderingDevice device, CloudShaderPrograms programs, bool msaa,
        CloudPipelinePhase phase, CancellationToken closing = default) =>
        CreateCompute(device, programs.CreateAuroraShader(device, msaa, phase),
            CloudShaderPrograms.AuroraVersion(msaa), phase, closing);

    private static CloudTracePipeline CreateCompute(RenderingDevice device, Rid shader, StringName version,
        CloudPipelinePhase phase, CancellationToken closing)
    {
        closing.ThrowIfCancellationRequested();
        Rid pipeline = default;
        try
        {
            closing.ThrowIfCancellationRequested();
            ulong start = CloudPipelineTiming.Start();
            pipeline = device.ComputePipelineCreate(shader);
            if (!pipeline.IsValid) throw new InvalidOperationException($"Cannot create cloud compute pipeline {version}.");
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
