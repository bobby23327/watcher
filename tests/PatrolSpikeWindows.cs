using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class PatrolSpikeWindows
{
    private enum Relationship { ProcessorCore }
    private enum ProcessInformationClass { PowerThrottling = 4 }
    private const uint PowerStateVersion = 1;
    private const uint ExecutionSpeed = 1;
    private const int ErrorInsufficientBuffer = 122;

    internal static ulong UsePerformanceCores()
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            throw new PlatformNotSupportedException("The performance-core control requires Windows x64.");
        using var process = Process.GetCurrentProcess();
        ulong allowed = (ulong)process.ProcessorAffinity;
        ulong cores = ReadPerformanceMask() & allowed;
        if (cores == 0) throw new InvalidOperationException("The process affinity does not include a performance core.");
        var power = new PowerState { Version = PowerStateVersion, ControlMask = ExecutionSpeed };
        if (!SetProcessInformation(process.Handle, ProcessInformationClass.PowerThrottling, in power, Marshal.SizeOf<PowerState>()))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        process.ProcessorAffinity = (nint)cores;
        return cores;
    }

    private static ulong ReadPerformanceMask()
    {
        int length = 0;
        if (GetLogicalProcessorInformationEx(Relationship.ProcessorCore, null, ref length) ||
            Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var buffer = new byte[length];
        if (!GetLogicalProcessorInformationEx(Relationship.ProcessorCore, buffer, ref length))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return SelectPerformanceCores(buffer, length);
    }

    private static ulong SelectPerformanceCores(byte[] buffer, int length)
    {
        byte fastest = 0;
        ulong mask = 0;
        for (int offset = 0; offset < length;)
        {
            var core = MemoryMarshal.Read<CoreInfo>(buffer.AsSpan(offset));
            if (core.Size < Marshal.SizeOf<CoreInfo>() || core.Size > length - offset || core.GroupCount != 1 || core.Group != 0)
                throw new PlatformNotSupportedException("The diagnostic expects cores in one Windows processor group.");
            offset += core.Size;
            if (core.EfficiencyClass < fastest) continue;
            if (core.EfficiencyClass > fastest) mask = 0;
            fastest = core.EfficiencyClass;
            mask |= core.Mask;
        }
        return mask;
    }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct CoreInfo
    {
        [FieldOffset(4)] internal int Size;
        [FieldOffset(9)] internal byte EfficiencyClass;
        [FieldOffset(30)] internal ushort GroupCount;
        [FieldOffset(32)] internal ulong Mask;
        [FieldOffset(40)] internal ushort Group;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerState
    {
        internal uint Version;
        internal uint ControlMask;
        internal uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(Relationship relationship, [Out] byte[] buffer, ref int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(nint process, ProcessInformationClass kind, in PowerState value, int size);
}
