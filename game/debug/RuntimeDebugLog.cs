using Godot;
using System;

public sealed partial class RuntimeDebugLog : Logger
{
    internal enum Severity { Action, Warning, Error }

    internal readonly record struct Entry(DateTimeOffset Timestamp, Severity Level, string Source, string Message);
    internal readonly record struct Snapshot(long Revision, long Dropped, Entry[] Entries);

    internal const int Capacity = 256;
    private const int MaximumMessageLength = 1024;
    private const int MaximumSourceLength = 256;
    private readonly object _gate = new();
    private readonly Entry[] _entries = new Entry[Capacity];
    private int _next;
    private int _count;
    private long _revision;
    private bool _stopped;

    public override void _LogError(string function, string file, int line, string code, string rationale,
        bool editorNotify, int errorType, Godot.Collections.Array<ScriptBacktrace> scriptBacktraces)
    {
        var severity = (ErrorType)errorType == ErrorType.Warning ? Severity.Warning : Severity.Error;
        var message = string.IsNullOrWhiteSpace(rationale) ? code : rationale;
        Append(severity, ErrorSource(function, file, line), message);
    }

    internal void RecordAction(string message, bool failed = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        Append(failed ? Severity.Warning : Severity.Action, "控制台", message);
    }

    internal void StopCapture()
    {
        lock (_gate) _stopped = true;
    }

    internal Snapshot ReadSnapshot()
    {
        lock (_gate) return CopyEntries();
    }

    internal bool TryReadSnapshot(long knownRevision, out Snapshot snapshot)
    {
        lock (_gate)
        {
            if (knownRevision == _revision)
            {
                snapshot = default;
                return false;
            }
            snapshot = CopyEntries();
            return true;
        }
    }

    private void Append(Severity severity, string source, string message)
    {
        lock (_gate)
        {
            if (_stopped) return;
            _entries[_next] = new(DateTimeOffset.Now, severity, Limit(source, MaximumSourceLength),
                Limit(message, MaximumMessageLength));
            _next = (_next + 1) % Capacity;
            _count = Math.Min(_count + 1, Capacity);
            _revision++;
        }
    }

    private Snapshot CopyEntries()
    {
        var entries = new Entry[_count];
        int oldest = (_next - _count + Capacity) % Capacity;
        int beforeWrap = Math.Min(_count, Capacity - oldest);
        Array.Copy(_entries, oldest, entries, 0, beforeWrap);
        Array.Copy(_entries, 0, entries, beforeWrap, _count - beforeWrap);
        return new(_revision, _revision - _count, entries);
    }

    private static string ErrorSource(string function, string file, int line)
    {
        if (string.IsNullOrWhiteSpace(file)) return Limit(function, MaximumSourceLength);
        var path = Limit(file, MaximumSourceLength);
        return line > 0 ? $"{path}:{line}" : path;
    }

    private static string Limit(string text, int length) =>
        text.Length <= length ? text : string.Concat(text.AsSpan(0, length - 1), "…");
}
