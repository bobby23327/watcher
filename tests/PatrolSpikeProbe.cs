using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;

public partial class PatrolSpikeProbe : RefCounted
{
    private enum Phase { Idle, Armed, Processing, Complete }

    private readonly long _qpcOrigin = Stopwatch.GetTimestamp();
    private Phase _phase;
    private int _auditFrame;
    private long _engineFrame;
    private long _sceneBeginQpc;
    private long _sceneEndQpc;
    private long _threadTicks;
    private long _sceneGcTicks;
    private long _firstPhysicsQpc;
    private long _physicsStartQpc;
    private long _lastPhysicsQpc;
    private long _physicsQpc;
    private long _drawStartQpc;
    private long _firstInputQpc;
    private long _lastInputQpc;
    private int _inputCount;
    private readonly ErrorCounter _errors = new();

    public uint MainThreadId() => GetCurrentThreadId();
    public bool EtwEnabled() => PatrolFrameEvents.Instance.IsEnabled();
    public long GcPauseUs() => GC.GetTotalPauseDuration().Ticks / TimeSpan.TicksPerMicrosecond;
    public string QpcOrigin() => _qpcOrigin.ToString(CultureInfo.InvariantCulture);
    public long QpcFrequency() => Stopwatch.Frequency;
    public long RelativeQpc() => Stopwatch.GetTimestamp() - _qpcOrigin;
    public void StartErrorCounter() => OS.AddLogger(_errors);
    public void StopErrorCounter() => OS.RemoveLogger(_errors);
    public long ErrorCount() => _errors.Count;
    public long UsePerformanceCores() => checked((long)PatrolSpikeWindows.UsePerformanceCores());

    public void Arm(int auditFrame)
    {
        if (_phase != Phase.Idle) throw new InvalidOperationException("The previous scene frame is still armed.");
        _auditFrame = auditFrame;
        _phase = Phase.Armed;
    }

    public void BeginPhysics()
    {
        if (_phase != Phase.Armed) return;
        _physicsStartQpc = RelativeQpc();
        if (_firstPhysicsQpc == 0) _firstPhysicsQpc = _physicsStartQpc;
    }

    public void EndPhysics()
    {
        if (_phase != Phase.Armed) return;
        _lastPhysicsQpc = RelativeQpc();
        _physicsQpc += _lastPhysicsQpc - _physicsStartQpc;
    }

    public void ObserveInput()
    {
        if (_phase == Phase.Idle) return;
        _lastInputQpc = RelativeQpc();
        if (_inputCount++ == 0) _firstInputQpc = _lastInputQpc;
    }

    public void BeginDraw()
    {
        if (_phase != Phase.Complete) return;
        _drawStartQpc = RelativeQpc();
    }

    public long MarkDrawEnd(int auditFrame)
    {
        long qpc = RelativeQpc();
        PatrolFrameEvents.Instance.FrameDrawEnd(auditFrame, (long)Engine.GetProcessFrames());
        return qpc;
    }

    public void BeginScene()
    {
        if (_phase == Phase.Idle) return;
        if (_phase != Phase.Armed) throw new InvalidOperationException("Unexpected scene process begin.");
        _phase = Phase.Processing;
        _engineFrame = (long)Engine.GetProcessFrames();
        _threadTicks = ReadThreadTicks();
        _sceneGcTicks = GC.GetTotalPauseDuration().Ticks;
        PatrolFrameEvents.Instance.SceneProcessBegin(_auditFrame, _engineFrame);
        _sceneBeginQpc = RelativeQpc();
    }

    public void EndScene()
    {
        if (_phase == Phase.Idle) return;
        if (_phase != Phase.Processing) throw new InvalidOperationException("Unexpected scene process end.");
        _sceneEndQpc = RelativeQpc();
        PatrolFrameEvents.Instance.SceneProcessEnd(_auditFrame, _engineFrame);
        _threadTicks = ReadThreadTicks() - _threadTicks;
        _sceneGcTicks = GC.GetTotalPauseDuration().Ticks - _sceneGcTicks;
        _phase = Phase.Complete;
    }

    public bool FrameComplete() => _phase == Phase.Complete;

    public double[] TakeScene()
    {
        if (_phase != Phase.Complete) throw new InvalidOperationException("The scene process markers did not pair.");
        _phase = Phase.Idle;
        return [_engineFrame, _sceneBeginQpc, _sceneEndQpc, TimeSpan.FromTicks(_threadTicks).TotalMicroseconds,
            TimeSpan.FromTicks(_sceneGcTicks).TotalMicroseconds];
    }

    public double[] TakeEnginePhases()
    {
        double[] row = [_firstPhysicsQpc, _lastPhysicsQpc, _physicsQpc, _drawStartQpc,
            _firstInputQpc, _lastInputQpc, _inputCount];
        _firstPhysicsQpc = _lastPhysicsQpc = _physicsQpc = _drawStartQpc = 0;
        _firstInputQpc = _lastInputQpc = _inputCount = 0;
        return row;
    }

    private static long ReadThreadTicks()
    {
        if (!GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return kernel + user;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(nint thread, out long created, out long exited, out long kernel, out long user);

    private sealed partial class ErrorCounter : Logger
    {
        private long _count;
        internal long Count => Interlocked.Read(ref _count);

        public override void _LogError(string function, string file, int line, string code, string rationale,
            bool editorNotify, int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
        {
            if ((ErrorType)errorType != ErrorType.Warning) Interlocked.Increment(ref _count);
        }
    }

    [EventSource(Name = "Watcher-PatrolFrames", Guid = "c1acac68-0deb-4e79-9c16-8cefd078cb74")]
    private sealed class PatrolFrameEvents : EventSource
    {
        internal static readonly PatrolFrameEvents Instance = new();

        private PatrolFrameEvents() : base(EventSourceSettings.EtwSelfDescribingEventFormat) { }

        [Event(1, Level = EventLevel.Informational)]
        public void SceneProcessBegin(long auditFrame, long godotFrame) => WriteEvent(1, auditFrame, godotFrame);

        [Event(2, Level = EventLevel.Informational)]
        public void SceneProcessEnd(long auditFrame, long godotFrame) => WriteEvent(2, auditFrame, godotFrame);

        [Event(3, Level = EventLevel.Informational)]
        public void FrameDrawEnd(long auditFrame, long godotFrame) => WriteEvent(3, auditFrame, godotFrame);
    }
}
