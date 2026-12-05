using Godot;
using System;
using System.Collections.Generic;
using System.IO;

public partial class BakeCloudShaders : ResourceBake
{
    private static readonly RenderingDevice.ShaderStage[] TraceStages = [RenderingDevice.ShaderStage.Compute];
    private static readonly RenderingDevice.ShaderStage[] ResolveStages = [RenderingDevice.ShaderStage.Vertex, RenderingDevice.ShaderStage.Fragment];
    private const string Header = "#version 450\n";
    private const string Msaa = "#define CLOUD_MSAA\n";
    private const string Compact = "#define CLOUD_COMPACT_HISTORY\n";
    private readonly record struct Variant(StringName Name, string Defines, RenderingDevice.ShaderStage[] Stages);

    private static IEnumerable<Variant> Variants()
    {
        foreach (bool compact in new[] { false, true })
        {
            string history = compact ? Compact : "";
            yield return new(CloudShaderPrograms.Version(true, false, compact), history, TraceStages);
            yield return new(CloudShaderPrograms.Version(false, false, compact), history, ResolveStages);
            yield return new(CloudShaderPrograms.Version(false, true, compact), history + Msaa, ResolveStages);
        }
        yield return new(CloudShaderPrograms.AuroraVersion, "", TraceStages);
        yield return new(CloudShaderPrograms.DepthVersion, "", TraceStages);
    }

    protected override void Bake()
    {
        var source = new CloudShaderSource();
        var args = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(args, "--check") >= 0)
            Verify(source);
        else if (Array.IndexOf(args, "--cache-d3d12") >= 0)
            WriteNative(CloudShaderPrograms.Load(source));
        else
            Write(source);
        Quit();
    }

    private static void Write(CloudShaderSource source)
    {
        var device = RenderingServer.GetRenderingDevice() ?? throw new InvalidOperationException("Baking cloud shaders requires Forward+.");
        using var file = new RDShaderFile();
        foreach (var variant in Variants()) CompileVariant(device, file, source, variant);
        file.SetMeta(CloudShaderPrograms.SourceFingerprint, source.Fingerprint);
        var error = ResourceSaver.Save(file, CloudShaderPrograms.Path, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new IOException($"Cannot save cloud programs ({error}).");
        GD.Print($"Baked cloud, aurora and MSAA depth programs to {CloudShaderPrograms.Path}.");
    }

    private static void CompileVariant(RenderingDevice device, RDShaderFile file, CloudShaderSource source, Variant variant)
    {
        string header = Header + variant.Defines;
        using var code = new RDShaderSource();
        if (variant.Stages == ResolveStages)
        {
            code.SourceVertex = header + source.Vertex;
            code.SourceFragment = header + source.Resolve;
        }
        else if (variant.Name == CloudShaderPrograms.AuroraVersion) code.SourceCompute = header + source.Aurora;
        else if (variant.Name == CloudShaderPrograms.DepthVersion) code.SourceCompute = header + source.Depth;
        else code.SourceCompute = header + source.Trace;
        using var bytecode = device.ShaderCompileSpirVFromSource(code);
        CheckStages(bytecode, variant.Name, variant.Stages);
        file.SetBytecode(bytecode, variant.Name);
    }

    private static void Verify(CloudShaderSource source)
    {
        var programs = CloudShaderPrograms.Load(source);
        foreach (var variant in Variants())
        {
            using var bytecode = programs.Read(variant.Name);
            CheckStages(bytecode, variant.Name, variant.Stages);
        }
        GD.Print("Cloud, aurora and MSAA depth programs match their source.");
    }

    private static void CheckStages(RDShaderSpirV bytecode, StringName version, RenderingDevice.ShaderStage[] stages)
    {
        foreach (var stage in stages)
        {
            string error = bytecode.GetStageCompileError(stage);
            if (!string.IsNullOrEmpty(error) || bytecode.GetStageBytecode(stage).Length == 0)
                throw new InvalidDataException($"Cloud shader {version}, {stage}: {error}");
        }
    }

    private static void WriteNative(CloudShaderPrograms programs)
    {
        if (RenderingServer.GetCurrentRenderingDriverName() != "d3d12")
            throw new InvalidOperationException("The native cloud cache requires the D3D12 rendering driver.");
        var device = RenderingServer.GetRenderingDevice() ?? throw new InvalidOperationException("The native cloud cache requires Forward+.");
        string directory = ProjectSettings.GlobalizePath(programs.NativeCacheDirectory(device));
        Directory.CreateDirectory(directory);
        foreach (var variant in Variants())
        {
            using var spirv = programs.Read(variant.Name);
            WriteNativeSpirV(device, directory, variant.Name, spirv);
        }
        GD.Print($"Prepared D3D12 cloud, aurora and MSAA depth programs in {directory}.");
    }

    private static void WriteNativeSpirV(RenderingDevice device, string directory, StringName version, RDShaderSpirV spirv)
    {
        byte[] binary = device.ShaderCompileBinaryFromSpirV(spirv, version.ToString());
        if (binary.Length == 0) throw new InvalidDataException($"Cannot prepare D3D12 cloud program {version}.");
        string path = Path.Combine(directory, $"{version}.bin");
        string staging = path + $".{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(staging, binary);
        File.Move(staging, path, overwrite: true);
    }
}
