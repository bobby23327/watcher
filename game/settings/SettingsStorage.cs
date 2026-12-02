using Godot;
using System;
using System.IO;
using System.Text;

internal static class SettingsStorage
{
    private const int CurrentVersion = 1;
    private const string Metadata = "settings";
    private const string VersionKey = "schema_version";
    private const string BackupSuffix = ".bak";

    internal static ConfigFile Load(string path) => Load(path, out _);

    internal static ConfigFile Load(string path, out bool recovered)
    {
        recovered = false;
        try
        {
            var result = Read(path);
            if (result != null) return result;
            recovered = File.Exists(Absolute(path) + BackupSuffix);
        }
        catch (SettingsVersionException failure)
        {
            GD.PushWarning(failure.Message);
            return new ConfigFile();
        }
        catch (Exception failure) when (IsReadFailure(failure))
        {
            GD.PushWarning(failure.Message);
            recovered = true;
        }
        return LoadBackup(path);
    }

    internal static ConfigFile LoadBackup(string path)
    {
        try { return Read(path + BackupSuffix) ?? new ConfigFile(); }
        catch (Exception failure) when (IsReadFailure(failure))
        {
            GD.PushWarning(failure.Message);
            return new ConfigFile();
        }
    }

    internal static void Save(string path, ConfigFile config, bool preserveBackup = false)
    {
        string primary = Absolute(path);
        bool rotate = CanRotate(path);
        config.SetValue(Metadata, VersionKey, CurrentVersion);
        string temporary = $"{primary}.{Guid.NewGuid():N}.tmp";
        try
        {
            WriteFlushed(temporary, config.EncodeToText());
            if (rotate && !preserveBackup)
                File.Replace(temporary, primary, primary + BackupSuffix);
            else
            {
                if (File.Exists(primary)) ArchiveUnreadable(primary);
                File.Move(temporary, primary, true);
            }
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static ConfigFile Read(string path)
    {
        var config = new ConfigFile();
        var result = config.Load(path);
        if (result == Error.Ok)
        {
            try { CheckVersion(config, path); return config; }
            catch (InvalidDataException) { config.Dispose(); throw; }
            catch (SettingsVersionException) { config.Dispose(); throw; }
        }
        config.Dispose();
        if (result == Error.FileNotFound) return null;
        throw new IOException($"Cannot read player settings {path}: {result}.");
    }

    private static void CheckVersion(ConfigFile config, string path)
    {
        var value = config.GetValue(Metadata, VersionKey, 0);
        if (value.VariantType != Variant.Type.Int || value.AsInt64() < 0)
            throw new InvalidDataException($"Invalid settings version in {path}.");
        if (value.AsInt64() > CurrentVersion)
            throw new SettingsVersionException($"Settings {path} were written by a newer game version.");
    }

    private static bool CanRotate(string path)
    {
        try { using var previous = Read(path); return previous != null; }
        catch (SettingsVersionException) { throw; }
        catch (Exception failure) when (IsReadFailure(failure)) { return false; }
    }

    private static void WriteFlushed(string path, string text)
    {
        using var file = new FileStream(path, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None);
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        file.Write(bytes);
        file.Flush(flushToDisk: true);
    }

    private static void ArchiveUnreadable(string path)
    {
        string archive = $"{path}.invalid-{Guid.NewGuid():N}";
        File.Copy(path, archive, overwrite: false);
    }

    private static string Absolute(string path) => ProjectSettings.GlobalizePath(path);

    private static bool IsReadFailure(Exception failure) =>
        failure is IOException or UnauthorizedAccessException or InvalidDataException;

    private sealed class SettingsVersionException(string message) : IOException(message);
}
