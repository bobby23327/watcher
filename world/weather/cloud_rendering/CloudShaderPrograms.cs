using Godot;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

internal sealed class CloudShaderPrograms
{
    internal const string Path = "res://world/weather/cloud_rendering/cloud_programs.res";
    internal static readonly StringName SourceFingerprint = "source_fingerprint";
    private static readonly StringName[] TraceVersions = ["trace", "trace_compact", "trace_msaa", "trace_msaa_compact"];
    private static readonly StringName[] ResolveVersions = ["resolve", "resolve_compact", "resolve_msaa", "resolve_msaa_compact"];
    private readonly RDShaderFile _file;
    private readonly string _fingerprint;

    private CloudShaderPrograms(RDShaderFile file, string fingerprint) => (_file, _fingerprint) = (file, fingerprint);

    internal static CloudShaderPrograms Load(CloudShaderSource source)
    {
        var file = GD.Load<RDShaderFile>(Path) ?? throw new InvalidDataException($"Missing cloud shader programs at {Path}.");
        string fingerprint = source.Fingerprint;
        if (!file.HasMeta(SourceFingerprint) || file.GetMeta(SourceFingerprint).AsString() != fingerprint)
            throw new InvalidDataException("Cloud shader programs are stale. Run BakeCloudShaders before building the game.");
        return new(file, fingerprint);
    }

    internal Rid CreateShader(RenderingDevice device, bool trace, bool msaa, bool compact)
    {
        var version = Version(trace, msaa, compact);
        if (RenderingServer.GetCurrentRenderingDriverName() == "d3d12")
        {
            string path = $"{NativeCacheDirectory(device)}/{version}.bin";
            if (Godot.FileAccess.FileExists(path))
                return device.ShaderCreateFromBytecode(Godot.FileAccess.GetFileAsBytes(path));
        }
        using var spirv = Read(trace, msaa, compact);
        return device.ShaderCreateFromSpirV(spirv);
    }

    internal string NativeCacheDirectory(RenderingDevice device)
    {
        // RenderingDevice bytecode belongs to the exact driver and engine that produced it.
        string identity = $"{RenderingServer.GetCurrentRenderingDriverName()}\n{device.GetDevicePipelineCacheUuid()}\n" +
            $"{Engine.GetVersionInfo()["hash"]}\n{_fingerprint}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return $"user://cloud_shader_cache/{hash}";
    }

    internal RDShaderSpirV Read(bool trace, bool msaa, bool compact) =>
        _file.GetSpirV(Version(trace, msaa, compact))
            ?? throw new InvalidDataException($"Missing cloud shader variant {Version(trace, msaa, compact)} in {Path}.");

    internal static StringName Version(bool trace, bool msaa, bool compact) =>
        (trace ? TraceVersions : ResolveVersions)[(msaa ? 2 : 0) + (compact ? 1 : 0)];
}
