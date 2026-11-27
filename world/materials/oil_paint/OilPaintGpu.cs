using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class OilPaintGpu
{
    internal readonly record struct Kernel(Rid Shader, Rid Pipeline);

    private const int FinishBufferSize = 8 * sizeof(float);
    private readonly List<Rid> _handles = new();
    private Kernel _stripMoments, _tileMoments, _pairedMoments;
    internal RenderingDevice Device { get; private set; }
    internal Kernel Main { get; private set; }
    internal Kernel Copy { get; private set; }
    internal Rid Linear { get; private set; }
    internal Rid Nearest { get; private set; }
    internal Rid Repeat { get; private set; }
    internal Rid Finish { get; private set; }
    private (OilPaintFinishParameters Finish, OilPaintBrushTransition Brush)? _uploadedFinish;
    private OffshoreBeamGpu _offshore;
    internal OffshoreBeamGpu Offshore => _offshore ??= new OffshoreBeamGpu(this);

    internal bool Prepare(RDShaderFile main, RDShaderFile copy)
    {
        Device = RenderingServer.GetRenderingDevice();
        if (Device == null) return false;
        try
        {
            Main = Compile(main);
            Copy = Compile(copy);
            Linear = Sampler(RenderingDevice.SamplerFilter.Linear, RenderingDevice.SamplerRepeatMode.ClampToEdge);
            Nearest = Sampler(RenderingDevice.SamplerFilter.Nearest, RenderingDevice.SamplerRepeatMode.ClampToEdge);
            Repeat = Sampler(RenderingDevice.SamplerFilter.Linear, RenderingDevice.SamplerRepeatMode.Repeat);
            Finish = Own(Device.UniformBufferCreate(FinishBufferSize));
            if (Linear.IsValid && Nearest.IsValid && Repeat.IsValid && Finish.IsValid) return true;
        }
        catch
        {
            Release();
            throw;
        }
        Release();
        return false;
    }

    internal Kernel PrepareTileMoments(RDShaderFile file) => PrepareMoments(ref _tileMoments, file);

    internal Kernel PreparePairedMoments(RDShaderFile file) => PrepareMoments(ref _pairedMoments, file);

    internal Kernel PrepareStripMoments(RDShaderFile file) => PrepareMoments(ref _stripMoments, file);

    private Kernel PrepareMoments(ref Kernel kernel, RDShaderFile file)
    {
        if (!kernel.Pipeline.IsValid) kernel = Compile(file);
        return kernel;
    }

    internal void UploadFinish(OilPaintFinishParameters values, OilPaintBrushTransition brush)
    {
        if (_uploadedFinish == (values, brush)) return;
        ReadOnlySpan<float> data = [values.AnchorTexture ? 1f : 0f, (float)values.Highlights,
            values.NightAdaptation, values.PigmentGlaze ? 1f : 0f,
            brush.Radius, brush.ReferenceRadius, brush.Start, brush.End];
        var bytes = MemoryMarshal.AsBytes(data);
        if (Device.BufferUpdate(Finish, 0, (uint)bytes.Length, bytes) != Error.Ok)
            throw new InvalidOperationException("Cannot upload oil paint finish parameters.");
        _uploadedFinish = (values, brush);
    }

    internal Kernel Compile(RDShaderFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var code = file.GetSpirV() ?? throw new InvalidOperationException($"No compute SPIR-V in {file.ResourcePath}.");
        string error = code.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"{file.ResourcePath}: {error}");
        var shader = Device.ShaderCreateFromSpirV(code);
        if (!shader.IsValid) throw new InvalidOperationException($"Cannot create the shader for {file.ResourcePath}.");
        var pipeline = Device.ComputePipelineCreate(shader);
        if (pipeline.IsValid) return new(Own(shader), Own(pipeline));
        Device.FreeRid(shader);
        throw new InvalidOperationException($"Cannot create the compute pipeline for {file.ResourcePath}.");
    }

    private Rid Sampler(RenderingDevice.SamplerFilter filter, RenderingDevice.SamplerRepeatMode wrap)
    {
        using var state = new RDSamplerState { MinFilter = filter, MagFilter = filter, MipFilter = filter,
            RepeatU = wrap, RepeatV = wrap };
        return Own(Device.SamplerCreate(state));
    }

    internal Rid Own(Rid handle)
    {
        if (handle.IsValid) _handles.Add(handle);
        return handle;
    }

    // A deferred release may outlive the native compositor resource that requested it.
    internal void ReleaseOnRenderThread() => RenderingServer.CallOnRenderThread(Callable.From(Release));

    private void Release()
    {
        for (int i = _handles.Count - 1; i >= 0; i--) Device.FreeRid(_handles[i]);
        _handles.Clear();
        _offshore = null;
        Main = Copy = _stripMoments = _tileMoments = _pairedMoments = default;
        Linear = Nearest = Repeat = default;
        Finish = default;
        _uploadedFinish = null;
        Device = null;
    }
}
