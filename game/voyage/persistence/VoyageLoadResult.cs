#nullable enable
using System;
using System.IO;

public enum VoyageLoadStatus
{
    Missing, Loaded, RecoveredBackup, Invalid, Unavailable, UnsupportedVersion, FutureVersion, InvalidContent,
    OversizedUnknownVersion,
}
public enum VoyageSaveSource { Primary, Backup }
public enum VoyageCoastRevision { OriginalWatch = 1, WindowWatch = 2 }

public readonly record struct VoyageLoadResult
{
    private readonly VoyageSnapshot? _snapshot;

    public VoyageLoadStatus Status { get; }
    public VoyageSaveSource Source { get; }
    public long? Version { get; }
    public string Detail { get; }
    public VoyageCoastRevision CoastRevision => HasSnapshot && Version is { } version ? (VoyageCoastRevision)version :
        throw new InvalidOperationException($"Voyage load status {Status} has no coast revision.");
    public bool HasSnapshot => Status is VoyageLoadStatus.Loaded or VoyageLoadStatus.RecoveredBackup;
    internal bool RequiresProtection => Status is VoyageLoadStatus.FutureVersion or VoyageLoadStatus.OversizedUnknownVersion;
    internal int? LegacySupplySeed { get; }
    internal VoyageKeeperCheckpoint? KeeperCheckpoint { get; }
    public VoyageSnapshot Snapshot => _snapshot ??
        throw new InvalidOperationException($"Voyage load status {Status} has no snapshot.");

    internal VoyageLoadResult(VoyageLoadStatus status, VoyageSaveSource source, long? version, string detail,
        VoyageSnapshot? snapshot = null, int? legacySupplySeed = null, VoyageKeeperCheckpoint? keeperCheckpoint = null)
    {
        Status = status;
        Source = source;
        Version = version;
        Detail = detail;
        _snapshot = snapshot;
        LegacySupplySeed = legacySupplySeed;
        KeeperCheckpoint = keeperCheckpoint;
    }
}

internal sealed class VoyageProtectedSaveException(VoyageLoadStatus status, string detail) : IOException(detail)
{
    internal VoyageLoadStatus Status { get; } = status;
}
