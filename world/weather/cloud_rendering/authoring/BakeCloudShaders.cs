using Godot;
using System;
using System.IO;

public partial class BakeCloudShaders : ResourceBake
{
    private static readonly RenderingDevice.ShaderStage[] TraceStages = [RenderingDevice.ShaderStage.Compute];
    private static readonly RenderingDevice.ShaderStage[] ResolveStages = [RenderingDevice.ShaderStage.Vertex, RenderingDevice.ShaderStage.Fragment];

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
        var file = new RDShaderFile();
        for (int variant = 0; variant < 4; variant++)
            CompileVariant(device, file, source, (variant & 2) != 0, (variant & 1) != 0);
        CompileAuroraVariant(device, file, source, msaa: false);
        CompileAuroraVariant(device, file, source, msaa: true);
        file.SetMeta(CloudShaderPrograms.SourceFingerprint, source.Fingerprint);
        var error = ResourceSaver.Save(file, CloudShaderPrograms.Path, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new IOException($"Cannot save cloud programs ({error}).");
        GD.Print($"Baked ten cloud and aurora programs to {CloudShaderPrograms.Path}.");
    }

    private static void CompileAuroraVariant(RenderingDevice device, RDShaderFile file, CloudShaderSource source, bool msaa)
    {
        string header = msaa ? "#version 450\n#define CLOUD_MSAA\n" : "#version 450\n";
        using var aurora = new RDShaderSource { SourceCompute = header + source.Aurora };
        Compile(device, file, aurora, CloudShaderPrograms.AuroraVersion(msaa), TraceStages);
    }

    private static void CompileVariant(RenderingDevice device, RDShaderFile file, CloudShaderSource source, bool msaa, bool compact)
    {
        string header = "#version 450\n";
        if (msaa) header += "#define CLOUD_MSAA\n";
        if (compact) header += "#define CLOUD_COMPACT_HISTORY\n";
        using var trace = new RDShaderSource { SourceCompute = header + source.Trace };
        using var resolve = new RDShaderSource { SourceVertex = header + source.Vertex, SourceFragment = header + source.Resolve };
        Compile(device, file, trace, CloudShaderPrograms.Version(true, msaa, compact), TraceStages);
        Compile(device, file, resolve, CloudShaderPrograms.Version(false, msaa, compact), ResolveStages);
    }

    private static void Compile(RenderingDevice device, RDShaderFile file, RDShaderSource source, StringName version,
        RenderingDevice.ShaderStage[] stages)
    {
        using var bytecode = device.ShaderCompileSpirVFromSource(source);
        CheckStages(bytecode, version, stages);
        file.SetBytecode(bytecode, version);
    }

    private static void Verify(CloudShaderSource source)
    {
        var programs = CloudShaderPrograms.Load(source);
        for (int variant = 0; variant < 4; variant++)
        {
            bool msaa = (variant & 2) != 0, compact = (variant & 1) != 0;
            using var trace = programs.Read(true, msaa, compact);
            using var resolve = programs.Read(false, msaa, compact);
            CheckStages(trace, CloudShaderPrograms.Version(true, msaa, compact), TraceStages);
            CheckStages(resolve, CloudShaderPrograms.Version(false, msaa, compact), ResolveStages);
        }
        for (int variant = 0; variant < 2; variant++)
        {
            bool msaa = variant != 0;
            using var aurora = programs.ReadAurora(msaa);
            CheckStages(aurora, CloudShaderPrograms.AuroraVersion(msaa), TraceStages);
        }
        GD.Print("Cloud shader programs match their source and include all ten variants.");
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
        for (int variant = 0; variant < 4; variant++)
        {
            bool msaa = (variant & 2) != 0, compact = (variant & 1) != 0;
            WriteNativeProgram(device, programs, directory, true, msaa, compact);
            WriteNativeProgram(device, programs, directory, false, msaa, compact);
        }
        WriteNativeAuroraProgram(device, programs, directory, msaa: false);
        WriteNativeAuroraProgram(device, programs, directory, msaa: true);
        GD.Print($"Prepared the ten D3D12 cloud and aurora programs in {directory}.");
    }

    private static void WriteNativeProgram(RenderingDevice device, CloudShaderPrograms programs, string directory, bool trace, bool msaa, bool compact)
    {
        var version = CloudShaderPrograms.Version(trace, msaa, compact);
        using var spirv = programs.Read(trace, msaa, compact);
        WriteNativeSpirV(device, directory, version, spirv);
    }

    private static void WriteNativeAuroraProgram(RenderingDevice device, CloudShaderPrograms programs, string directory, bool msaa)
    {
        var version = CloudShaderPrograms.AuroraVersion(msaa);
        using var spirv = programs.ReadAurora(msaa);
        WriteNativeSpirV(device, directory, version, spirv);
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
