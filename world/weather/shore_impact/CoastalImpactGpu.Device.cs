using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed partial class CoastalImpactGpu
{
    private readonly RenderingDevice _device;
    private Rid _shader, _pipeline, _eventImage, _spentImage, _sprayImage, _clamp, _wrap, _cellBuffer, _cellSet, _seaSet;
    private Rid _alignShader, _alignPipeline, _alignSet;
    private Fields _bound;
    private Rid _backwashBuffer;
    private Backwash _uploadedBackwash;
    private Rid _wetImage;
    private int _textureLimit, _wetPageRows;
    private Vector2I _wetSize;

    private void Initialize()
    {
        _textureLimit = checked((int)_device.LimitGet(RenderingDevice.Limit.MaxTextureSize2D));
        if (_textureLimit < SprayHeight)
            throw new InvalidOperationException($"Coastal spray history requires {SprayHeight} texels. The device supports {_textureLimit}.");
        // Keep the head texels in the first page and extend rings sideways without remapping existing texels.
        const int maximumRows = Side * (1 + WetSlots);
        int maximumPages = _textureLimit / Side;
        _wetPageRows = Math.Max(Side * 5, (maximumRows + maximumPages - 1) / maximumPages);
        (_shader, _pipeline) = StartupComputePreparation.TakeOrCompile(_device, ImpactShaderPath);
        (_alignShader, _alignPipeline) = StartupComputePreparation.TakeOrCompile(_device, AlignmentShaderPath);
        _clamp = Sampler(RenderingDevice.SamplerRepeatMode.ClampToEdge);
        _wrap = Sampler(RenderingDevice.SamplerRepeatMode.Repeat);
        var initialBackwash = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref _uploadedBackwash, 1));
        _backwashBuffer = Require(_device.UniformBufferCreate((uint)initialBackwash.Length, initialBackwash), "shore drainage mapping");
        _eventImage = Image(RenderingDevice.DataFormat.R32G32B32A32Sfloat);
        _spentImage = Image(RenderingDevice.DataFormat.R32Uint);
        _sprayImage = Image(RenderingDevice.DataFormat.R32G32B32A32Sfloat, SprayHeight);
        _wetSize = new(Side, Side);
        _wetImage = Image(RenderingDevice.DataFormat.R32G32B32A32Sfloat);
        _wetHistory.TextureRdRid = _wetImage;
        ClearHistory(clearSpray: true, clearWet: true);
        _events.TextureRdRid = _eventImage;
        _sprayHistory.TextureRdRid = _sprayImage;
    }

    private Rid Image(RenderingDevice.DataFormat format, int height = Side, int width = Side)
    {
        if (width > _textureLimit || height > _textureLimit)
            throw new ArgumentOutOfRangeException(nameof(width), $"Coastal texture {width}x{height} exceeds {_textureLimit} texels.");
        using var layout = new RDTextureFormat { Width = (uint)width, Height = (uint)height, Format = format,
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

    private void ClearHistory(bool clearSpray, bool clearWet)
    {
        ClearImage(_eventImage);
        ClearImage(_spentImage);
        if (clearSpray) ClearImage(_sprayImage);
        if (clearWet) ClearImage(_wetImage);
    }

    private void ClearImage(Rid image)
    {
        if (_device.TextureClear(image, new Color(0, 0, 0, 0), 0, 1, 0, 1) != Error.Ok)
            throw new InvalidOperationException("Could not clear coastal impact history.");
    }

    private void Evaluate(Forcing forcing, Fields input, Backwash drainage, Survey survey, float tide)
    {
        if (survey != null) ReplaceCells(survey);
        if (forcing.Count == 0) return;
        BindSea(input);
        UpdateBackwash(drainage);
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
        Align(list, new AlignmentFrame(forcing.Clock, forcing.Count, tide, survey != null ? 1 : 0));
        _device.ComputeListEnd();
    }

    private void UpdateSleepingSurvey(Survey survey)
    {
        ReplaceCells(survey);
        if (survey.Rows.Length == 0) return;
        long list = _device.ComputeListBegin();
        Align(list, new AlignmentFrame(0f, survey.Rows.Length, 0f, -1));
        _device.ComputeListEnd();
    }

    private void Align(long list, AlignmentFrame observation)
    {
        _device.ComputeListBindComputePipeline(list, _alignPipeline);
        _device.ComputeListBindUniformSet(list, _alignSet, 0);
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref observation, 1));
        _device.ComputeListSetPushConstant(list, bytes, (uint)bytes.Length);
        _device.ComputeListDispatch(list, (uint)((observation.Count + WorkgroupWidth - 1) / WorkgroupWidth), 1, 1);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AlignmentFrame(float Clock, int Count, float Tide, int SurveyMode);

    private void ReplaceCells(Survey survey)
    {
        Free(ref _alignSet);
        Free(ref _cellSet);
        Free(ref _cellBuffer);
        GrowWetHistory(survey.WetCapacity);
        if (survey.Rows.Length == 0) return;
        var bytes = MemoryMarshal.AsBytes(survey.Rows.AsSpan()).ToArray();
        _cellBuffer = Require(_device.StorageBufferCreate((uint)bytes.Length, bytes), "coastal cell buffer");
        _cellSet = CreateSet(_shader, 0, Binding(0, RenderingDevice.UniformType.StorageBuffer, _cellBuffer),
            Binding(1, RenderingDevice.UniformType.Image, _eventImage), Binding(2, RenderingDevice.UniformType.Image, _spentImage),
            Binding(3, RenderingDevice.UniformType.Image, _sprayImage));
        _alignSet = CreateSet(_alignShader, 0, Binding(0, RenderingDevice.UniformType.StorageBuffer, _cellBuffer),
            Binding(1, RenderingDevice.UniformType.Image, _eventImage), Binding(2, RenderingDevice.UniformType.Image, _sprayImage),
            Binding(3, RenderingDevice.UniformType.Image, _wetImage));
    }

    private void GrowWetHistory(int sites)
    {
        int rows = Side + (checked(sites * WetSlots) + Side - 1) / Side;
        var size = new Vector2I(Side * ((rows + _wetPageRows - 1) / _wetPageRows), Math.Min(rows, _wetPageRows));
        if (size.X <= _wetSize.X && size.Y <= _wetSize.Y) return;
        Rid grown = Image(RenderingDevice.DataFormat.R32G32B32A32Sfloat, size.Y, size.X);
        ClearImage(grown);
        var retained = new Vector3(_wetSize.X, _wetSize.Y, 1);
        if (_device.TextureCopy(_wetImage, grown, Vector3.Zero, Vector3.Zero, retained, 0, 0, 0, 0) != Error.Ok)
            throw new InvalidOperationException("Could not retain the wet contact rings while growing their atlas.");
        _wetHistory.TextureRdRid = grown;
        Free(ref _wetImage);
        _wetImage = grown;
        _wetSize = size;
    }

    private void UpdateBackwash(Backwash water)
    {
        if (water == _uploadedBackwash) return;
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref water, 1));
        if (_device.BufferUpdate(_backwashBuffer, 0, (uint)bytes.Length, bytes) != Error.Ok)
            throw new InvalidOperationException("Could not upload the shore drainage mapping.");
        _uploadedBackwash = water;
    }

    private void BindSea(Fields input)
    {
        if (_bound == input && _seaSet.IsValid && _device.UniformSetIsValid(_seaSet)) return;
        if (_seaSet.IsValid && _device.UniformSetIsValid(_seaSet)) Free(ref _seaSet);
        _seaSet = CreateSet(_shader, 1, Sampled(0, _wrap, input.Fft), Sampled(1, _clamp, input.Shelter),
            Sampled(2, _clamp, input.Bed), Sampled(3, _clamp, input.Packets), Sampled(4, _clamp, input.Crossing),
            Sampled(5, _clamp, input.Backwash),
            Binding(6, RenderingDevice.UniformType.UniformBuffer, _backwashBuffer));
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
        _wetHistory.TextureRdRid = default;
        _wetHistory.Dispose();
        _events.TextureRdRid = default;
        _events.Dispose();
        _sprayHistory.TextureRdRid = default;
        _sprayHistory.Dispose();
        if (_seaSet.IsValid && _device.UniformSetIsValid(_seaSet)) Free(ref _seaSet);
        Free(ref _alignSet);
        Free(ref _cellSet);
        Free(ref _cellBuffer);
        Free(ref _backwashBuffer);
        Free(ref _pipeline);
        Free(ref _shader);
        Free(ref _alignPipeline);
        Free(ref _alignShader);
        Free(ref _wetImage);
        Free(ref _eventImage);
        Free(ref _spentImage);
        Free(ref _sprayImage);
        Free(ref _clamp);
        Free(ref _wrap);
    }
}
