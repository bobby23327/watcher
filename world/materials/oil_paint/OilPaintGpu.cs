using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class OilPaintGpu
{
    internal readonly record struct Kernel(Rid Shader, Rid Pipeline);
    internal readonly record struct WindowTextures(Rid Color, Rid Depth);
    internal enum WindowPass { Tile, Paired, BandTile, BandPaired, Horizontal, Vertical, WideVertical }
    internal enum UniformPass
    {
        Copy, Paint, Tile, Paired, BandTile, BandPaired, StripHorizontal, StripVertical,
        LensFinish, Shaft, ShaftComposite, Highlight, StarHorizontal, StarVertical,
        ShaftCamera, ShaftCompositeCamera, StarCamera,
    }

    internal readonly record struct Binding(int Slot, RenderingDevice.UniformType Type, Rid First, Rid Second = default)
    {
        internal static Binding Image(int slot, Rid texture) => new(slot, RenderingDevice.UniformType.Image, texture);
        internal static Binding Sampled(int slot, Rid sampler, Rid texture) =>
            new(slot, RenderingDevice.UniformType.SamplerWithTexture, sampler, texture);
        internal static Binding Buffer(int slot, Rid buffer) => new(slot, RenderingDevice.UniformType.UniformBuffer, buffer);
    }

    private readonly record struct SetEntry(Rid Shader, uint Index, Binding[] Bindings, Rid Uniforms);

    private const int FinishBufferSize = 12 * sizeof(float);
    // Render callbacks can alternate eyes and viewports before the render targets are recreated.
    private const int SetsPerPass = 4;
    private static readonly StringName[] DepthVersions =
        [null, null, "tile", "paired", "horizontal", "vertical", "wide_vertical"];
    private static readonly StringName[] ColorVersions =
        ["tile", "paired", "tile_color", "paired_color", "horizontal_color", "vertical_color", "wide_vertical_color"];
    private static readonly int PassCount = Enum.GetValues<UniformPass>().Length;
    private readonly SetEntry[] _sets = new SetEntry[PassCount * SetsPerPass];
    private readonly int[] _nextSets = new int[PassCount];
    private readonly List<Rid> _handles = new();
    private readonly Kernel[] _moments = new Kernel[2 * ColorVersions.Length];
    internal RenderingDevice Device { get; private set; }
    internal Kernel Main { get; private set; }
    internal Kernel Copy { get; private set; }
    internal Rid Linear { get; private set; }
    internal Rid Nearest { get; private set; }
    internal Rid Repeat { get; private set; }
    internal Rid Finish { get; private set; }
    private (OilPaintFinishParameters Finish, OilPaintBrushTransition Brush, Vector4 InverseZ)? _uploadedFinish;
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

    internal Kernel PrepareMoments(RDShaderFile file, WindowPass pass, bool depth)
    {
        ref var kernel = ref _moments[(int)pass + (depth ? 0 : ColorVersions.Length)];
        if (!kernel.Pipeline.IsValid) kernel = Compile(file, (depth ? DepthVersions : ColorVersions)[(int)pass]);
        return kernel;
    }

    internal Rid Uniforms(UniformPass pass, Rid shader, ReadOnlySpan<Binding> bindings, uint index = 0)
    {
        int start = (int)pass * SetsPerPass;
        for (int i = start; i < start + SetsPerPass; i++)
        {
            ref var entry = ref _sets[i];
            if (entry.Shader != shader || entry.Index != index || !bindings.SequenceEqual(entry.Bindings)) continue;
            if (!Device.UniformSetIsValid(entry.Uniforms))
                entry = entry with { Uniforms = CreateSet(shader, index, bindings) };
            return entry.Uniforms;
        }

        ref int next = ref _nextSets[(int)pass];
        var uniforms = CreateSet(shader, index, bindings);
        _sets[start + next] = new(shader, index, bindings.ToArray(), uniforms);
        next = (next + 1) % SetsPerPass;
        return uniforms;
    }

    private static Rid CreateSet(Rid shader, uint index, ReadOnlySpan<Binding> bindings)
    {
        Godot.Collections.Array<RDUniform> uniforms = [];
        using var storage = (Godot.Collections.Array)uniforms;
        try
        {
            foreach (var binding in bindings)
            {
                var uniform = new RDUniform { Binding = binding.Slot, UniformType = binding.Type };
                uniforms.Add(uniform);
                uniform.AddId(binding.First);
                if (binding.Second.IsValid) uniform.AddId(binding.Second);
            }
            var set = UniformSetCacheRD.GetCache(shader, index, uniforms);
            return set.IsValid ? set : throw new InvalidOperationException("Invalid oil paint shader bindings.");
        }
        finally
        {
            foreach (var uniform in uniforms) uniform.Dispose();
        }
    }

    internal void UploadFinish(OilPaintFinishParameters values, OilPaintBrushTransition brush, Vector4 inverseZ)
    {
        if (_uploadedFinish == (values, brush, inverseZ)) return;
        ReadOnlySpan<float> data = [values.AnchorTexture ? 1f : 0f, (float)values.Highlights,
            values.NightAdaptation, values.PigmentGlaze ? 1f : 0f,
            brush.Radius, brush.ReferenceRadius, brush.Start, brush.End,
            inverseZ.X, inverseZ.Y, inverseZ.Z, inverseZ.W];
        var bytes = MemoryMarshal.AsBytes(data);
        if (Device.BufferUpdate(Finish, 0, (uint)bytes.Length, bytes) != Error.Ok)
            throw new InvalidOperationException("Cannot upload oil paint finish parameters.");
        _uploadedFinish = (values, brush, inverseZ);
    }

    internal Kernel Compile(RDShaderFile file, StringName version = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        using var code = (version == null ? file.GetSpirV() : file.GetSpirV(version))
            ?? throw new InvalidOperationException($"No compute SPIR-V in {file.ResourcePath}.");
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
        Main = Copy = default;
        Array.Clear(_moments);
        Array.Clear(_sets);
        Array.Clear(_nextSets);
        Linear = Nearest = Repeat = default;
        Finish = default;
        _uploadedFinish = null;
        Device = null;
    }
}
