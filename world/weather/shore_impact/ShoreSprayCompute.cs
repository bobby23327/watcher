using Godot;
using System;

internal sealed class ShoreSprayCompute : IDisposable
{
    internal enum Pass { Capture, CaptureMist, Resolve, ResolveMsaa }
    internal readonly record struct Images(Rid First, Rid Second, Rid Third, Rid Fourth, Rid Optional = default);
    private const int Workgroup = 8;
    private readonly RenderingDevice _device;
    private readonly Rid _shader, _pipeline;
    private readonly Pass _pass;
    private readonly Rid _sampler;
    private Images _bound;
    private Rid _uniforms;

    internal ShoreSprayCompute(RenderingDevice device, RDShaderFile file, Pass pass, Rid sampler)
    {
        _device = device;
        _pass = pass;
        _sampler = sampler;
        string variant = pass switch { Pass.Capture => "plain", Pass.CaptureMist => "mist", Pass.Resolve => "single",
            Pass.ResolveMsaa => "msaa", _ => throw new ArgumentOutOfRangeException(nameof(pass)) };
        using var spirv = file.GetSpirV(variant);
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
        foreach (Rid image in new[] { images.First, images.Second, images.Third, images.Fourth, images.Optional })
        {
            if (bindings.Count == 4 && _pass is Pass.Resolve or Pass.Capture) break;
            var uniform = new RDUniform { Binding = bindings.Count, UniformType = ImageBinding(bindings.Count) };
            if (uniform.UniformType == RenderingDevice.UniformType.SamplerWithTexture) uniform.AddId(_sampler);
            uniform.AddId(image);
            bindings.Add(uniform);
        }
        _uniforms = Require(_device.UniformSetCreate(bindings, _shader, 0), "shore spray images");
        foreach (var binding in bindings) binding.Dispose();
        _bound = images;
    }

    private RenderingDevice.UniformType ImageBinding(int index) => index switch {
        0 or 1 => RenderingDevice.UniformType.SamplerWithTexture,
        4 when _pass == Pass.CaptureMist => RenderingDevice.UniformType.SamplerWithTexture,
        2 when _pass == Pass.Resolve => RenderingDevice.UniformType.SamplerWithTexture,
        2 or 4 when _pass == Pass.ResolveMsaa => RenderingDevice.UniformType.Texture,
        _ => RenderingDevice.UniformType.Image
    };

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
