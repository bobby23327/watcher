using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed partial class CoastalImpactGpu
{
    private readonly RenderingDevice _device;
    private readonly RDShaderFile _source;
    private Rid _shader, _pipeline, _eventImage, _spentImage, _sprayImage, _crestImage, _clamp, _wrap, _cellBuffer, _cellSet, _seaSet;
    private readonly RDShaderFile _alignment = GD.Load<RDShaderFile>("res://world/weather/shore_impact/align_coastal_surge.glsl")
        ?? throw new InvalidOperationException("The coastal surge alignment shader is missing.");
    private Rid _alignShader, _alignPipeline, _alignSet;
    private Fields _bound;

    private (Rid, Rid) CreateKernel(RDShaderFile source)
    {
        using var spirv = source.GetSpirV();
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
        var shader = Require(_device.ShaderCreateFromSpirV(spirv), source.ResourcePath);
        return (shader, Require(_device.ComputePipelineCreate(shader), source.ResourcePath));
    }

    private void Initialize()
    {
        (_shader, _pipeline) = CreateKernel(_source);
        (_alignShader, _alignPipeline) = CreateKernel(_alignment);
        _clamp = Sampler(RenderingDevice.SamplerRepeatMode.ClampToEdge);
        _wrap = Sampler(RenderingDevice.SamplerRepeatMode.Repeat);
        _eventImage = Image(RenderingDevice.DataFormat.R32G32B32A32Sfloat);
        _spentImage = Image(RenderingDevice.DataFormat.R32Uint);
        _sprayImage = Image(RenderingDevice.DataFormat.R32G32B32A32Sfloat, Side * SpraySlots * (SprayBands + 1));
        _crestImage = Image(RenderingDevice.DataFormat.R32Sfloat);
        ClearHistory(clearSpray: true);
        _events.TextureRdRid = _eventImage;
        _sprayHistory.TextureRdRid = _sprayImage;
        _crestAtShore.TextureRdRid = _crestImage;
    }

    private Rid Image(RenderingDevice.DataFormat format, int height = Side)
    {
        using var layout = new RDTextureFormat { Width = Side, Height = (uint)height, Format = format,
            UsageBits = RenderingDevice.TextureUsageBits.StorageBit | RenderingDevice.TextureUsageBits.SamplingBit
                | RenderingDevice.TextureUsageBits.CanCopyFromBit | RenderingDevice.TextureUsageBits.CanCopyToBit };
        using var view = new RDTextureView();
        return Require(_device.TextureCreate(layout, view), "coastal history image");
    }

    private Rid Sampler(RenderingDevice.SamplerRepeatMode horizontal)
    {
        using var state = new RDSamplerState {
            MinFilter = RenderingDevice.SamplerFilter.Linear, MagFilter = RenderingDevice.SamplerFilter.Linear,
            RepeatU = horizontal, RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge };
        return Require(_device.SamplerCreate(state), "coastal sampler");
    }

    private void ClearHistory(bool clearSpray)
    {
        ClearImage(_eventImage);
        ClearImage(_spentImage);
        ClearImage(_crestImage);
        if (clearSpray) ClearImage(_sprayImage);
    }

    private void ClearImage(Rid image)
    {
        if (_device.TextureClear(image, new Color(0, 0, 0, 0), 0, 1, 0, 1) != Error.Ok)
            throw new InvalidOperationException("Could not clear coastal impact history.");
    }

    private void Evaluate(Forcing forcing, Fields input, Survey survey)
    {
        if (survey != null) ReplaceCells(survey.Rows);
        if (forcing.Count == 0) return;
        BindSea(input);
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        _device.ComputeListBindUniformSet(list, _cellSet, 0);
        _device.ComputeListBindUniformSet(list, _seaSet, 1);
        var data = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref forcing, 1));
        _device.ComputeListSetPushConstant(list, data, (uint)data.Length);
        uint groups = (uint)((forcing.Count + WorkgroupWidth - 1) / WorkgroupWidth);
        _device.ComputeListDispatch(list, groups, 1, 1);
        // Neighbors must all see the completed trigger pass, including across GPU workgroups.
        _device.ComputeListAddBarrier(list);
        _device.ComputeListBindComputePipeline(list, _alignPipeline);
        _device.ComputeListBindUniformSet(list, _alignSet, 0);
        var observation = new AlignmentFrame(forcing.Clock, forcing.Count);
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref observation, 1));
        _device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _device.ComputeListDispatch(list, groups, 1, 1);
        _device.ComputeListEnd();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AlignmentFrame(float Clock, int Count);

    private void ReplaceCells(Cell[] cells)
    {
        Free(ref _alignSet);
        Free(ref _cellSet);
        Free(ref _cellBuffer);
        if (cells.Length == 0) return;
        var bytes = MemoryMarshal.AsBytes(cells.AsSpan()).ToArray();
        _cellBuffer = Require(_device.StorageBufferCreate((uint)bytes.Length, bytes), "coastal cell buffer");
        _cellSet = CreateSet(_shader, 0, Binding(0, RenderingDevice.UniformType.StorageBuffer, _cellBuffer),
            Binding(1, RenderingDevice.UniformType.Image, _eventImage), Binding(2, RenderingDevice.UniformType.Image, _spentImage),
            Binding(3, RenderingDevice.UniformType.Image, _sprayImage), Binding(4, RenderingDevice.UniformType.Image, _crestImage));
        _alignSet = CreateSet(_alignShader, 0, Binding(0, RenderingDevice.UniformType.StorageBuffer, _cellBuffer),
            Binding(1, RenderingDevice.UniformType.Image, _eventImage), Binding(2, RenderingDevice.UniformType.Image, _sprayImage));
    }

    private void BindSea(Fields input)
    {
        if (_bound == input && _seaSet.IsValid && _device.UniformSetIsValid(_seaSet)) return;
        if (_seaSet.IsValid && _device.UniformSetIsValid(_seaSet)) Free(ref _seaSet);
        _seaSet = CreateSet(_shader, 1, Sampled(0, _wrap, input.Fft), Sampled(1, _clamp, input.Shelter),
            Sampled(2, _clamp, input.Bed), Sampled(3, _clamp, input.Packets), Sampled(4, _clamp, input.Crossing),
            Sampled(5, _clamp, input.WaveEvents));
        _bound = input;
    }

    private RDUniform Sampled(int slot, Rid sampler, Rid texture) =>
        Binding(slot, RenderingDevice.UniformType.SamplerWithTexture, sampler,
            Require(RenderingServer.TextureGetRdTexture(texture), "ocean input texture"));

    private static RDUniform Binding(int index, RenderingDevice.UniformType kind, params Rid[] ids)
    {
        var binding = new RDUniform { Binding = index, UniformType = kind };
        foreach (var id in ids) binding.AddId(id);
        return binding;
    }

    private Rid CreateSet(Rid shader, uint index, params RDUniform[] bindings)
    {
        var layout = new Godot.Collections.Array<RDUniform>(bindings);
        var set = _device.UniformSetCreate(layout, shader, index);
        foreach (var binding in bindings) binding.Dispose();
        return Require(set, "coastal bindings");
    }

    private static Rid Require(Rid id, string resource) => id.IsValid ? id
        : throw new InvalidOperationException($"Could not create {resource}.");

    private void Free(ref Rid id)
    {
        if (id.IsValid) _device.FreeRid(id);
        id = default;
    }

    private void Release()
    {
        _events.TextureRdRid = default;
        _events.Dispose();
        _sprayHistory.TextureRdRid = default;
        _sprayHistory.Dispose();
        _crestAtShore.TextureRdRid = default;
        _crestAtShore.Dispose();
        if (_seaSet.IsValid && _device.UniformSetIsValid(_seaSet)) Free(ref _seaSet);
        Free(ref _alignSet);
        Free(ref _cellSet);
        Free(ref _cellBuffer);
        Free(ref _pipeline);
        Free(ref _shader);
        Free(ref _alignPipeline);
        Free(ref _alignShader);
        Free(ref _eventImage);
        Free(ref _spentImage);
        Free(ref _sprayImage);
        Free(ref _crestImage);
        Free(ref _clamp);
        Free(ref _wrap);
    }
}
