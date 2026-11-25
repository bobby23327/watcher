using Godot;
using System;

internal sealed class ShoreSprayCompute : IDisposable
{
    internal readonly record struct Images(Rid First, Rid Second, Rid Third, Rid Fourth);
    private const int Workgroup = 8;
    private readonly RenderingDevice _device;
    private readonly Rid _shader, _pipeline;
    private readonly int _sampledSlots;
    private readonly Rid _sampler;
    private Images _bound;
    private Rid _uniforms;

    internal ShoreSprayCompute(RenderingDevice device, RDShaderFile file, int sampledSlots, Rid sampler)
    {
        _device = device;
        _sampledSlots = sampledSlots;
        _sampler = sampler;
        using var spirv = file.GetSpirV();
        string error = spirv.GetStageCompileError(RenderingDevice.ShaderStage.Compute);
        if (error.Length != 0) throw new InvalidOperationException(error);
        _shader = Require(device.ShaderCreateFromSpirV(spirv), file.ResourcePath);
        _pipeline = Require(device.ComputePipelineCreate(_shader), file.ResourcePath);
    }

    internal void Dispatch(Vector2I size, Images images, ReadOnlySpan<byte> parameters)
    {
        if (images != _bound || !_uniforms.IsValid || !_device.UniformSetIsValid(_uniforms))
            Bind(images);
        long list = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(list, _pipeline);
        _device.ComputeListBindUniformSet(list, _uniforms, 0);
        if (!parameters.IsEmpty) _device.ComputeListSetPushConstant(list, parameters, (uint)parameters.Length);
        _device.ComputeListDispatch(list, (uint)((size.X + Workgroup - 1) / Workgroup), (uint)((size.Y + Workgroup - 1) / Workgroup), 1);
        _device.ComputeListEnd();
    }

    private void Bind(Images images)
    {
        FreeUniforms();
        var bindings = new Godot.Collections.Array<RDUniform>();
        foreach (Rid image in new[] { images.First, images.Second, images.Third, images.Fourth })
        {
            bool sampled = bindings.Count < _sampledSlots;
            var uniform = new RDUniform { Binding = bindings.Count, UniformType = sampled
                ? RenderingDevice.UniformType.SamplerWithTexture : RenderingDevice.UniformType.Image };
            if (sampled) uniform.AddId(_sampler);
            uniform.AddId(image);
            bindings.Add(uniform);
        }
        _uniforms = Require(_device.UniformSetCreate(bindings, _shader, 0), "shore spray images");
        foreach (var binding in bindings) binding.Dispose();
        _bound = images;
    }

    internal static Rid Require(Rid handle, string name) => handle.IsValid ? handle
        : throw new InvalidOperationException($"Could not allocate {name}.");

    private void FreeUniforms()
    {
        if (_uniforms.IsValid && _device.UniformSetIsValid(_uniforms)) _device.FreeRid(_uniforms);
        _uniforms = default;
    }

    public void Dispose()
    {
        FreeUniforms();
        _device.FreeRid(_pipeline);
        _device.FreeRid(_shader);
    }
}
