using Godot;
using System;

internal enum CloudPipelinePhase { Loading, Callback }

internal static class CloudPipelineTiming
{
    private static readonly bool Enabled = Array.IndexOf(OS.GetCmdlineUserArgs(), "--render-stages") >= 0;

    internal static ulong Start() => Enabled ? Time.GetTicksUsec() : 0;

    internal static void End(StringName version, CloudPipelinePhase phase, string operation, ulong start)
    {
        if (Enabled)
            GD.Print($"Cloud init operation={operation} version={version} phase={phase} start_us={start} duration_us={Time.GetTicksUsec() - start}");
    }
}
