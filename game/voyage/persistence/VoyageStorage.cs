#nullable enable
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class VoyageStorage
{
    public const string DefaultPath = "user://voyage.json";
    private const int MaximumSaveBytes = 64 * 1024;
    private static readonly object FileGate = new();
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<VoyageSaveMooring>(allowIntegerValues: false) },
    };

    private readonly record struct Envelope(
        [property: JsonRequired] VoyageCoastRevision Version,
        [property: JsonRequired] VoyageSnapshot Snapshot);

    private readonly string _primaryPath;
    private readonly string _directory;
    private string BackupPath => _primaryPath + ".bak";

    public VoyageStorage(string path = DefaultPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _primaryPath = Path.GetFullPath(path.StartsWith("user://", StringComparison.Ordinal)
            ? Godot.ProjectSettings.GlobalizePath(path)
            : path);
        if (Path.EndsInDirectorySeparator(_primaryPath))
            throw new ArgumentException("The voyage storage path must name a file.", nameof(path));
        _directory = Path.GetDirectoryName(_primaryPath)
            ?? throw new ArgumentException("The voyage storage path has no parent directory.", nameof(path));
    }

    public VoyageLoadResult Load()
    {
        lock (FileGate)
        {
            var primary = Read(_primaryPath);
            if (primary.HasSnapshot) return primary;
            var backup = Read(BackupPath);
            if (backup.HasSnapshot)
                return new(VoyageLoadStatus.RecoveredBackup, primary.Detail, backup.Snapshot, backup.CoastRevision);
            return CombineFailures(primary, backup);
        }
    }

    public void Save(VoyageSnapshot snapshot)
    {
        VoyageSnapshotValidation.Validate(snapshot);
        lock (FileGate) Write(snapshot);
    }

    private void Write(VoyageSnapshot snapshot)
    {
        Directory.CreateDirectory(_directory);
        string pending = _primaryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WritePending(pending, snapshot);
            var primary = Read(_primaryPath);
            if (primary.Status == VoyageLoadStatus.Unavailable)
                throw new IOException(primary.Detail);
            // Rotating a corrupt primary would discard the last recoverable snapshot.
            if (primary.HasSnapshot) File.Replace(pending, _primaryPath, BackupPath);
            else File.Move(pending, _primaryPath, overwrite: true);
        }
        finally
        {
            File.Delete(pending);
        }
    }

    private static void WritePending(string path, VoyageSnapshot snapshot)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, new Envelope(VoyageCoastRevision.WindowWatch, snapshot), Format);
        if (stream.Length > MaximumSaveBytes)
            throw new InvalidDataException("The voyage snapshot exceeds its storage limit.");
        stream.Flush(flushToDisk: true);
    }

    private static VoyageLoadResult Read(string path)
    {
        try { return ReadSnapshot(path); }
        catch (FileNotFoundException) { return new(VoyageLoadStatus.Missing, $"No snapshot exists at {path}."); }
        catch (DirectoryNotFoundException) { return new(VoyageLoadStatus.Missing, $"No snapshot exists at {path}."); }
        catch (JsonException error) { return new(VoyageLoadStatus.Invalid, $"{path}: {error.Message}"); }
        catch (InvalidDataException error) { return new(VoyageLoadStatus.Invalid, $"{path}: {error.Message}"); }
        catch (IOException error) { return new(VoyageLoadStatus.Unavailable, $"{path}: {error.Message}"); }
        catch (UnauthorizedAccessException error) { return new(VoyageLoadStatus.Unavailable, $"{path}: {error.Message}"); }
    }

    private static VoyageLoadResult ReadSnapshot(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > MaximumSaveBytes)
            throw new InvalidDataException("The voyage snapshot exceeds its storage limit.");
        var envelope = JsonSerializer.Deserialize<Envelope>(stream, Format);
        if (!Enum.IsDefined(envelope.Version))
            throw new InvalidDataException($"Voyage snapshot version {(int)envelope.Version} is unsupported.");
        if (envelope.Snapshot == null)
            throw new InvalidDataException("The voyage snapshot body is missing.");
        VoyageSnapshotValidation.Validate(envelope.Snapshot);
        return new(VoyageLoadStatus.Loaded, snapshot: envelope.Snapshot, coastRevision: envelope.Version);
    }

    private static VoyageLoadResult CombineFailures(VoyageLoadResult primary, VoyageLoadResult backup)
    {
        if (primary.Status == VoyageLoadStatus.Missing && backup.Status == VoyageLoadStatus.Missing)
            return primary;
        var status = primary.Status == VoyageLoadStatus.Unavailable || backup.Status == VoyageLoadStatus.Unavailable
            ? VoyageLoadStatus.Unavailable
            : VoyageLoadStatus.Invalid;
        return new(status, $"{primary.Detail} {backup.Detail}");
    }
}
