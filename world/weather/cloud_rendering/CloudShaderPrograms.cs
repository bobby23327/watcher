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
    private static readonly StringName[] AuroraVersions = ["aurora", "aurora_msaa"];
    private readonly RDShaderFile _file;
    internal string Fingerprint { get; }

    private CloudShaderPrograms(RDShaderFile file, string fingerprint) => (_file, Fingerprint) = (file, fingerprint);

    internal static CloudShaderPrograms Load(CloudShaderSource source)
    {
        var file = GD.Load<RDShaderFile>(Path) ?? throw new InvalidDataException($"Missing cloud shader programs at {Path}.");
        string fingerprint = source.Fingerprint;
        if (!file.HasMeta(SourceFingerprint) || file.GetMeta(SourceFingerprint).AsString() != fingerprint)
            throw new InvalidDataException("Cloud shader programs are stale. Run BakeCloudShaders before building the game.");
        return new(file, fingerprint);
    }

    internal Rid CreateShader(RenderingDevice device, bool trace, bool msaa, bool compact, CloudPipelinePhase phase) =>
        CreateShader(device, Version(trace, msaa, compact), phase);

    internal Rid CreateAuroraShader(RenderingDevice device, bool msaa, CloudPipelinePhase phase) =>
        CreateShader(device, AuroraVersion(msaa), phase);

    private Rid CreateShader(RenderingDevice device, StringName version, CloudPipelinePhase phase)
    {
        byte[] binary = NativeProgram(device, version, phase);
        ulong start = CloudPipelineTiming.Start();
        Rid shader = device.ShaderCreateFromBytecode(binary);
        if (!shader.IsValid) throw new InvalidOperationException($"Cannot create cloud shader {version}.");
        CloudPipelineTiming.End(version, phase, "shader_create", start);
        return shader;
    }

    private byte[] NativeProgram(RenderingDevice device, StringName version, CloudPipelinePhase phase)
    {
        ulong start = CloudPipelineTiming.Start();
        if (RenderingServer.GetCurrentRenderingDriverName() == "d3d12")
        {
            string path = $"{NativeCacheDirectory(device)}/{version}.bin";
            if (Godot.FileAccess.FileExists(path))
            {
                var cached = Godot.FileAccess.GetFileAsBytes(path);
                if (cached.Length == 0) throw new IOException($"Cannot read cloud shader cache {path}.");
                CloudPipelineTiming.End(version, phase, "native_cache", start);
                return cached;
            }
        }
        using var spirv = Read(version);
        var binary = device.ShaderCompileBinaryFromSpirV(spirv);
        if (binary.Length == 0) throw new InvalidOperationException($"Cannot translate cloud shader {version}.");
        CloudPipelineTiming.End(version, phase, "spirv_to_native", start);
        return binary;
    }

    internal string NativeCacheDirectory(RenderingDevice device)
    {
        // RenderingDevice bytecode belongs to the exact driver and engine that produced it.
        string identity = $"{RenderingServer.GetCurrentRenderingDriverName()}\n{device.GetDevicePipelineCacheUuid()}\n" +
            $"{Engine.GetVersionInfo()["hash"]}\n{Fingerprint}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return $"user://cloud_shader_cache/{hash}";
    }

    internal RDShaderSpirV Read(bool trace, bool msaa, bool compact) => Read(Version(trace, msaa, compact));

    internal RDShaderSpirV ReadAurora(bool msaa) => Read(AuroraVersion(msaa));

    private RDShaderSpirV Read(StringName version) =>
        _file.GetSpirV(version)
            ?? throw new InvalidDataException($"Missing cloud shader variant {version} in {Path}.");

    internal static StringName Version(bool trace, bool msaa, bool compact) =>
        (trace ? TraceVersions : ResolveVersions)[(msaa ? 2 : 0) + (compact ? 1 : 0)];

    internal static StringName AuroraVersion(bool msaa) => AuroraVersions[msaa ? 1 : 0];
}
