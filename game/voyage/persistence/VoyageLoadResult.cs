#nullable enable
using System;

public enum VoyageLoadStatus { Missing, Loaded, RecoveredBackup, Invalid, Unavailable }

public readonly record struct VoyageLoadResult
{
    private readonly VoyageSnapshot? _snapshot;

    public VoyageLoadStatus Status { get; }
    public string Detail { get; }
    public bool HasSnapshot => Status is VoyageLoadStatus.Loaded or VoyageLoadStatus.RecoveredBackup;
    public VoyageSnapshot Snapshot => _snapshot ??
        throw new InvalidOperationException($"Voyage load status {Status} has no snapshot.");

    internal VoyageLoadResult(VoyageLoadStatus status, string detail = "", VoyageSnapshot? snapshot = null)
    {
        Status = status;
        Detail = detail;
        _snapshot = snapshot;
    }
}
