using Godot;
using System;
using System.Linq;

[Tool]
[GlobalClass]
public partial class OilPaintEffect : CompositorEffect
{
    public enum Axis
    {
        Horizontal,
        Vertical,
    }

    public static readonly RDShaderFile Program = GD.Load<RDShaderFile>("res://world/materials/oil_paint/oil_paint.glsl");
    public static readonly RDShaderFile Copy = GD.Load<RDShaderFile>("res://world/materials/oil_paint/copy_scene.glsl");
    public static readonly RDShaderFile Moments = GD.Load<RDShaderFile>("res://world/materials/oil_paint/quadrant_moments.glsl");
    private static readonly RDShaderFile TileMoments = GD.Load<RDShaderFile>("res://world/materials/oil_paint/quadrant_tile.glsl");
    public static readonly Texture2D Brush = GD.Load<Texture2D>("res://world/materials/impasto.png");
    public const string Context = "watcher_oil_paint";
    public const string Source = "scene_copy";
    public const int LocalSize = 8;
    public const int StripeLanes = 64;
    public const int MaxRadius = 48;
    private const int TileRadiusLimit = 8;
    private static readonly Vector2I MomentTile = new(16, 8);
    public const RenderingDevice.TextureUsageBits CopyUsage = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.StorageBit;
    private RenderingDevice _device;
    private Rid _shader = new Rid();
    private Rid _pipeline = new Rid();
    private Rid _momentShader = new Rid();
    private Rid _momentPipeline = new Rid();
    private Rid _tileShader;
    private Rid _tilePipeline;
    private Rid _copyShader = new Rid();
    private Rid _copyPipeline = new Rid();
    private Rid _linear = new Rid();
    private Rid _nearest = new Rid();
    private Rid _repeat = new Rid();
    private readonly object _settingsLock = new();
    private float[] _settings = new OilPaintProfile().Pack(0.0f);
    private bool _failed = false;
    private int _algorithmSlot = OilPaintProfile.Dials.Count + 1;
    private readonly int _strengthSlot = Array.IndexOf(OilPaintProfile.Dials.Keys.ToArray(), "strength");
    private readonly int _radiusSlot = Array.IndexOf(OilPaintProfile.Dials.Keys.ToArray(), "radius");

    public OilPaintEffect()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
        AccessResolvedColor = true;
        AccessResolvedDepth = true;
    }

    public void Apply(OilPaintProfile profile, float split)
    {
        if (!(split >= 0.0f && split <= 1.0f))
            throw new InvalidOperationException("The comparison divider must be inside the viewport.");
        var snapshot = profile.Pack(split);
        lock (_settingsLock) _settings = snapshot;
    }

    public override void _RenderCallback(int _stage, RenderData data)
    {
        if (_failed)
            return;
        if (!_pipeline.IsValid && !PreparePipeline())
        {
            _failed = true;
            GD.PushError("Unable to initialize the oil paint compute pipeline.");
            return;
        }
        var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        var size = buffers.GetInternalSize();
        if (size.X == 0 || size.Y == 0)
            return;
        var camera = data.GetRenderSceneData().GetCamProjection();
        var settings = FrameConstants(camera);
        if (settings[_strengthSlot] <= 0.0f)
            return;
        var source = SceneCopy(buffers, size);
        for (int view = 0; view < buffers.GetViewCount(); view++)
        {
            DrawView(buffers, (int)view, source, size, settings);
        }
    }

    private bool PreparePipeline()
    {
        _device = RenderingServer.GetRenderingDevice();
        if (_device == null)
            return false;
        _shader = _device.ShaderCreateFromSpirV(Program.GetSpirV());
        _copyShader = _device.ShaderCreateFromSpirV(Copy.GetSpirV());
        _momentShader = _device.ShaderCreateFromSpirV(Moments.GetSpirV());
        _tileShader = _device.ShaderCreateFromSpirV(TileMoments.GetSpirV());
        if (!_shader.IsValid || !_copyShader.IsValid || !_momentShader.IsValid || !_tileShader.IsValid)
            return false;
        _pipeline = _device.ComputePipelineCreate(_shader);
        _copyPipeline = _device.ComputePipelineCreate(_copyShader);
        _momentPipeline = _device.ComputePipelineCreate(_momentShader);
        _tilePipeline = _device.ComputePipelineCreate(_tileShader);
        _linear = Sampler(RenderingDevice.SamplerFilter.Linear, RenderingDevice.SamplerRepeatMode.ClampToEdge);
        _nearest = Sampler(RenderingDevice.SamplerFilter.Nearest, RenderingDevice.SamplerRepeatMode.ClampToEdge);
        _repeat = Sampler(RenderingDevice.SamplerFilter.Linear, RenderingDevice.SamplerRepeatMode.Repeat);
        return _pipeline.IsValid && _copyPipeline.IsValid && _momentPipeline.IsValid && _tilePipeline.IsValid;
    }

    private Rid Sampler(RenderingDevice.SamplerFilter filter, RenderingDevice.SamplerRepeatMode wrap)
    {
        var state = new RDSamplerState();
        state.MinFilter = filter;
        state.MagFilter = filter;
        state.MipFilter = filter;
        state.RepeatU = wrap;
        state.RepeatV = wrap;
        return _device.SamplerCreate(state);
    }

    private Rid SceneCopy(RenderSceneBuffersRD buffers, Vector2I size)
    {
        if (buffers.HasTexture(Context, Source))
            return buffers.GetTexture(Context, Source);
        return buffers.CreateTexture(Context, Source, RenderingDevice.DataFormat.R16G16B16A16Sfloat, (uint)CopyUsage, RenderingDevice.TextureSamples.Samples1, size, (uint)1, (uint)1, false, false);
    }

    private float[] FrameConstants(Projection camera)
    {
        var inverse = camera.Inverse();
        lock (_settingsLock)
            return [.. _settings, inverse.Z.Z, inverse.W.Z, inverse.Z.W, inverse.W.W];
    }

    private void DrawView(RenderSceneBuffersRD buffers, int view, Rid source, Vector2I size, float[] parameters)
    {
        var target = buffers.GetColorLayer((uint)view, false);
        var groups = new Vector2I(Mathf.CeilToInt((float)size.X / LocalSize), Mathf.CeilToInt((float)size.Y / LocalSize));
        var depth = buffers.GetDepthLayer((uint)view, false);
        var kuwahara = (int)parameters[_algorithmSlot] == (int)OilPaintProfile.Algorithm.Kuwahara;
        var radius = Mathf.RoundToInt(parameters[_radiusSlot]);
        if (!kuwahara || radius > TileRadiusLimit) CopyFrame(target, source, groups);
        Godot.Collections.Array<Rid> inputs = [source, depth];
        var boxes = kuwahara ? MeasureRegions(buffers, target, inputs, size, radius, parameters[^4..]) : inputs;
        var bindings = Bindings(source, depth, target, boxes);
        Dispatch(_pipeline, bindings, groups, System.Runtime.InteropServices.MemoryMarshal.AsBytes(parameters.AsSpan()).ToArray());
    }

    private void CopyFrame(Rid target, Rid source, Vector2I groups)
    {
        var snapshot = UniformSetCacheRD.GetCache(_copyShader, 0, [Storage(0, target), Storage(1, source)]);
        Dispatch(_copyPipeline, snapshot, groups, Array.Empty<byte>());
    }

    private Godot.Collections.Array<Rid> MeasureRegions(RenderSceneBuffersRD buffers, Rid target, Godot.Collections.Array<Rid> inputs, Vector2I size, int radius, float[] projection)
    {
        var boxes = MomentTextures(buffers, "boxes", size + new Vector2I(MaxRadius, MaxRadius));
        if (radius <= TileRadiusLimit)
        {
            var uniforms = UniformSetCacheRD.GetCache(_tileShader, 0, [Storage(0, target), Sampled(1, _nearest, inputs[1]),
                Storage(2, boxes[0]), Storage(3, boxes[1]), Storage(4, inputs[0])]);
            ReduceTile(uniforms, size, radius, projection);
            return boxes;
        }
        var rows = MomentTextures(buffers, "rows", size + new Vector2I(MaxRadius, 0));
        Reduce(Axis.Horizontal, inputs, rows, size, radius, projection);
        Reduce(Axis.Vertical, rows, boxes, size, radius, projection);
        return boxes;
    }

    private Godot.Collections.Array<Rid> MomentTextures(RenderSceneBuffersRD buffers, StringName label, Vector2I size)
    {
        var bounds = new StringName(label.ToString() + "_depth");
        if (!buffers.HasTexture(Context, label))
        {
            buffers.CreateTexture(Context, label, RenderingDevice.DataFormat.R32G32B32A32Sfloat, (uint)CopyUsage, RenderingDevice.TextureSamples.Samples1, size, (uint)1, (uint)1, false, false);
            buffers.CreateTexture(Context, bounds, RenderingDevice.DataFormat.R16G16Sfloat, (uint)CopyUsage, RenderingDevice.TextureSamples.Samples1, size, (uint)1, (uint)1, false, false);
        }
        return new Godot.Collections.Array<Rid> { buffers.GetTexture(Context, label), buffers.GetTexture(Context, bounds) };
    }

    private void Reduce(Axis axis, Godot.Collections.Array<Rid> inputs, Godot.Collections.Array<Rid> outputs, Vector2I size, int radius, float[] projection)
    {
        var uniforms = UniformSetCacheRD.GetCache(_momentShader, 0,
            [Sampled(0, _nearest, inputs[0]), Sampled(1, _nearest, inputs[1]), Storage(2, outputs[0]), Storage(3, outputs[1])]);
        float[] constants = [size.X, size.Y, radius, (float)axis, .. projection];
        var tiles = new Vector2I(Mathf.CeilToInt((float)(size.X + radius) / StripeLanes), size.Y);
        if (axis == Axis.Vertical)
        {
            tiles = new Vector2I(Mathf.CeilToInt((float)(size.Y + radius) / StripeLanes), size.X + radius);
        }
        Dispatch(_momentPipeline, uniforms, tiles, System.Runtime.InteropServices.MemoryMarshal.AsBytes(constants.AsSpan()).ToArray());
    }

    private void ReduceTile(Rid uniforms, Vector2I size, int radius, float[] projection)
    {
        var extent = size + Vector2I.One * radius;
        var groups = (extent + MomentTile - Vector2I.One) / MomentTile;
        int[] window = [size.X, size.Y, radius, 0];
        byte[] constants = [.. System.Runtime.InteropServices.MemoryMarshal.AsBytes(window.AsSpan()),
            .. System.Runtime.InteropServices.MemoryMarshal.AsBytes(projection.AsSpan())];
        Dispatch(_tilePipeline, uniforms, groups, constants);
    }

    private void Dispatch(Rid pipeline, Rid uniforms, Vector2I groups, byte[] constants)
    {
        var commands = _device.ComputeListBegin();
        _device.ComputeListBindComputePipeline(commands, pipeline);
        _device.ComputeListBindUniformSet(commands, uniforms, (uint)0);
        if (constants.Length != 0)
        {
            _device.ComputeListSetPushConstant(commands, constants, (uint)constants.Length);
        }
        _device.ComputeListDispatch(commands, (uint)groups.X, (uint)groups.Y, (uint)1);
        _device.ComputeListEnd();
    }

    private Rid Bindings(Rid source, Rid depth, Rid target, Godot.Collections.Array<Rid> boxes)
    {
        var brush = RenderingServer.TextureGetRdTexture(Brush.GetRid());
        Godot.Collections.Array<RDUniform> bindings = new() { Sampled(0, _linear, source), Sampled(1, _nearest, depth), Sampled(2, _repeat, brush) };
        bindings.Add(Storage(3, target));
        bindings.Add(Sampled(4, _nearest, boxes[0]));
        bindings.Add(Sampled(5, _nearest, boxes[1]));
        return UniformSetCacheRD.GetCache(_shader, (uint)0, bindings);
    }

    private RDUniform Storage(int slot, Rid image)
    {
        var uniform = new RDUniform();
        uniform.UniformType = RenderingDevice.UniformType.Image;
        uniform.Binding = slot;
        uniform.AddId(image);
        return uniform;
    }

    private RDUniform Sampled(int slot, Rid sampler, Rid texture)
    {
        var uniform = new RDUniform();
        uniform.UniformType = RenderingDevice.UniformType.SamplerWithTexture;
        uniform.Binding = slot;
        uniform.AddId(sampler);
        uniform.AddId(texture);
        return uniform;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete && GodotObject.IsInstanceValid(_device))
            ReleaseGpuResources();
    }

    internal void ReleaseOnRenderThread()
    {
        RenderingServer.CallOnRenderThread(Callable.From(ReleaseGpuResources));
    }

    private void ReleaseGpuResources()
    {
        if (!GodotObject.IsInstanceValid(_device))
            return;

        Rid[] handles = [_pipeline, _copyPipeline, _momentPipeline, _tilePipeline, _shader, _copyShader, _momentShader, _tileShader, _linear, _nearest, _repeat];
        foreach (var handle in handles)
            if (handle.IsValid)
                _device.FreeRid(handle);

        _pipeline = _copyPipeline = _momentPipeline = default;
        _tilePipeline = _tileShader = default;
        _shader = _copyShader = _momentShader = default;
        _linear = _nearest = _repeat = default;
        _device = null;
    }
}
