using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class CoastalBakeIndex
{
    private const string IndexPath = "res://world/coastal_detail/baked/source_fingerprints.tres";
    private readonly Dictionary<string, string> _fileHashes = new(StringComparer.Ordinal);
    private readonly Resource _index;

    internal CoastalBakeIndex()
    {
        _index = ResourceLoader.Exists(IndexPath) ? GD.Load<Resource>(IndexPath) : new Resource();
    }

    internal void BeginUpdate() => _fileHashes.Clear();

    internal bool TryGetStamp(ulong key, ulong fingerprint, out ulong stamp)
    {
        stamp = default;
        using var entry = new StringName($"source_{key:x}");
        if (!_index.HasMeta(entry)) return false;
        var recorded = _index.GetMeta(entry).AsStringArray();
        if (recorded.Length != 2) throw new InvalidDataException($"Invalid coastal bake index entry {entry}.");
        if (recorded[0] != fingerprint.ToString("x16")) return false;
        stamp = Convert.ToUInt64(recorded[1], 16);
        return true;
    }

    internal void Record(ulong key, ulong fingerprint, ulong stamp) =>
        _index.SetMeta($"source_{key:x}", new[] { fingerprint.ToString("x16"), stamp.ToString("x16") });

    internal void Save()
    {
        var status = ResourceSaver.Save(_index, IndexPath);
        if (status != Error.Ok) throw new IOException($"Cannot save coastal source fingerprints: {status}.");
    }

    internal ulong? Fingerprint(CoastPart part, List<CoastPart> grounds, ulong settings)
    {
        if (AssetStamp(part) is not ulong input) return null;
        ulong stamp = DetailStamp.Mix(input, settings);
        foreach (var ground in grounds.OrderBy(ground => ground.Input.SitePath, StringComparer.Ordinal))
        {
            if (AssetStamp(ground) is not ulong support) return null;
            stamp = DetailStamp.Mix(stamp, support);
        }
        return stamp;
    }

    private ulong? AssetStamp(CoastPart part)
    {
        if (part.MeshModified) return null;
        var input = part.Input;
        string meshPath = input.Mesh.ResourcePath;
        if (!meshPath.StartsWith("res://", StringComparison.Ordinal)) return null;
        string source = meshPath.Split("::", 2, StringSplitOptions.None)[0];
        if (!_fileHashes.TryGetValue(source, out var hash)) _fileHashes[source] = hash = ReadHash(source);
        if (string.IsNullOrEmpty(hash)) return null;
        ulong stamp = DetailStamp.Text($"{meshPath}|{hash}|{input.SitePath}|{input.Role}|{input.Finish}|{input.JointFinishes}");
        for (int i = 0; i < input.Mesh.GetSurfaceCount(); i++)
            stamp = DetailStamp.Mix(stamp, DetailStamp.Text(input.Mesh.SurfaceGetMaterial(i)?.ResourceName ?? ""));
        if (input.Role == CoastRole.Steel) return stamp;
        stamp = DetailStamp.Point(stamp, input.Pose.Origin);
        for (int axis = 0; axis < 3; axis++) stamp = DetailStamp.Point(stamp, input.Pose.Basis[axis]);
        return stamp;
    }

    private static string ReadHash(string source)
    {
        // Hash the asset Godot loads. Exported projects can omit the source of imported meshes.
        if (Godot.FileAccess.FileExists(source + ".import"))
        {
            using var remap = new ConfigFile();
            var status = remap.Load(source + ".import");
            if (status != Error.Ok) throw new InvalidDataException($"Cannot read coastal mesh import {source}: {status}.");
            source = remap.GetValue("remap", "path", "").AsString();
        }
        return Godot.FileAccess.FileExists(source) ? Godot.FileAccess.GetSha256(source) : null;
    }
}
