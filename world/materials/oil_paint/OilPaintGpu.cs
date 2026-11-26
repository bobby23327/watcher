using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class OilPaintGpu
{
    internal readonly record struct Kernel(Rid Shader, Rid Pipeline);

    private const int FinishBufferSize = 4 * sizeof(float);
    private readonly List<Rid> _handles = new();
    internal RenderingDevice Device { get; private set; }
    internal Kernel Main { get; private set; }
    internal Kernel Copy { get; private set; }
    internal Kernel Moments { get; private set; }
    internal Kernel Tile { get; private set; }
    internal Rid Linear { get; private set; }
    internal Rid Nearest { get; private set; }
    internal Rid Repeat { get; private set; }
    internal Rid Finish { get; private set; }
    private OilPaintFinishParameters? _uploadedFinish;
    private OffshoreBeamGpu _offshore;
    internal OffshoreBeamGpu Offshore => _offshore ??= new OffshoreBeamGpu(this);

    internal bool Prepare(RDShaderFile main, RDShaderFile copy, RDShaderFile moments, RDShaderFile tile)
    {
        Device = RenderingServer.GetRenderingDevice();
        if (Device == null) return false;
        Main = Compile(main);
        Copy = Compile(copy);
        Moments = Compile(moments);
        Tile = Compile(tile);
        Linear = Sampler(RenderingDevice.SamplerFilter.Linear, RenderingDevice.SamplerRepeatMode.ClampToEdge);
        Nearest = Sampler(RenderingDevice.SamplerFilter.Nearest, RenderingDevice.SamplerRepeatMode.ClampToEdge);
        Repeat = Sampler(RenderingDevice.SamplerFilter.Linear, RenderingDevice.SamplerRepeatMode.Repeat);
        Finish = Own(Device.UniformBufferCreate(FinishBufferSize));
        if (Main.Pipeline.IsValid && Copy.Pipeline.IsValid && Moments.Pipeline.IsValid && Tile.Pipeline.IsValid &&
            Linear.IsValid && Nearest.IsValid && Repeat.IsValid && Finish.IsValid) return true;
        Release();
        return false;
    }

    internal void UploadFinish(OilPaintFinishParameters values)
    {
        if (_uploadedFinish == values) return;
        ReadOnlySpan<float> data = [values.AnchorTexture ? 1f : 0f, (float)values.Highlights,
            values.NightAdaptation, values.PigmentGlaze ? 1f : 0f];
        var bytes = MemoryMarshal.AsBytes(data);
        if (Device.BufferUpdate(Finish, 0, (uint)bytes.Length, bytes) != Error.Ok)
            throw new InvalidOperationException("Cannot upload oil paint finish parameters.");
        _uploadedFinish = values;
    }

    internal Kernel Compile(RDShaderFile file)
    {
        using var code = file.GetSpirV();
        string error = code.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException($"{file.ResourcePath}: {error}");
        var shader = Own(Device.ShaderCreateFromSpirV(code));
        return new(shader, shader.IsValid ? Own(Device.ComputePipelineCreate(shader)) : default);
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
        Main = Copy = Moments = Tile = default;
        Linear = Nearest = Repeat = default;
        Finish = default;
        _uploadedFinish = null;
        Device = null;
    }
}
