#nullable enable
using System;

public enum VoyageLoadStatus { Missing, Loaded, RecoveredBackup, Invalid, Unavailable }
public enum VoyageCoastRevision { OriginalWatch = 1, WindowWatch = 2 }

public readonly record struct VoyageLoadResult
{
    private readonly VoyageSnapshot? _snapshot;

    public VoyageLoadStatus Status { get; }
    public string Detail { get; }
    public VoyageCoastRevision CoastRevision { get; }
    public bool HasSnapshot => Status is VoyageLoadStatus.Loaded or VoyageLoadStatus.RecoveredBackup;
    public VoyageSnapshot Snapshot => _snapshot ??
        throw new InvalidOperationException($"Voyage load status {Status} has no snapshot.");

    internal VoyageLoadResult(VoyageLoadStatus status, string detail = "", VoyageSnapshot? snapshot = null,
        VoyageCoastRevision coastRevision = VoyageCoastRevision.WindowWatch)
    {
        Status = status;
        Detail = detail;
        CoastRevision = coastRevision;
        _snapshot = snapshot;
    }
}
