using Godot;
using System.Collections.Generic;

internal sealed class OilPaintGpu
{
    internal readonly record struct Kernel(Rid Shader, Rid Pipeline);

    private readonly List<Rid> _handles = new();
    internal RenderingDevice Device { get; private set; }
    internal Kernel Main { get; private set; }
    internal Kernel Copy { get; private set; }
    internal Kernel Moments { get; private set; }
    internal Kernel Tile { get; private set; }
    internal Rid Linear { get; private set; }
    internal Rid Nearest { get; private set; }
    internal Rid Repeat { get; private set; }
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
        if (Main.Pipeline.IsValid && Copy.Pipeline.IsValid && Moments.Pipeline.IsValid && Tile.Pipeline.IsValid &&
            Linear.IsValid && Nearest.IsValid && Repeat.IsValid) return true;
        Release();
        return false;
    }

    internal Kernel Compile(RDShaderFile file)
    {
        using var code = file.GetSpirV();
        string error = code.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new System.InvalidOperationException($"{file.ResourcePath}: {error}");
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
        Device = null;
    }
}
