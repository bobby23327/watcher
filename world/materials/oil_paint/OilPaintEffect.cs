using Godot;
using System;
using System.Collections.Generic;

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
    private static readonly RDShaderFile PairedMoments = GD.Load<RDShaderFile>("res://world/materials/oil_paint/quadrant_pair.glsl");
    public static readonly Texture2D Brush = GD.Load<Texture2D>("res://world/materials/impasto.png");
    public const string Context = "watcher_oil_paint";
    public const string Source = "scene_copy";
    private static readonly StringName CoarseContext = Context + "_coarse";
    private static readonly StringName FineContext = Context + "_fine";
    private static readonly StringName StripContext = Context + "_strip";
    private static readonly StringName MomentColor = "color";
    private static readonly StringName MomentDepth = "depth";
    public const int LocalSize = 8;
    public const int StripeLanes = 64;
    private const int MaximumKuwaharaRenderHeight = 2160;
    private const int MaximumKuwaharaRadius = OilPaintProfile.MaximumBrushRadius * MaximumKuwaharaRenderHeight / OilPaintProfile.BrushReferenceHeight;
    private const int DirectionalBrush = -1;
    private const int SurfacePigmentBrush = -2;
    private const int TileRadiusLimit = 10;
    private const float FineBrushReferenceRadius = 2f;
    private const float FineBrushStartMetres = 2f;
    private const float FineBrushEndMetres = 11f;
    private static readonly Vector2I MomentTile = new(16, 8);
    public const RenderingDevice.TextureUsageBits CopyUsage = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.StorageBit;
    private readonly OilPaintGpu _gpu = new();
    private readonly object _settingsLock = new();
    private readonly HashSet<Rid> _waterEnvironments = new();
    private float[] _settings = new OilPaintProfile().Pack(0.0f);
    private bool _usesDepthBrush;
    private bool _failed;
    private Vector3 _strike;
    private Vector4 _storm;
    private OffshoreBeam _beam;
    private float _cloudSeconds;

    internal void PublishBeam(OffshoreBeam beam, float cloudSeconds)
    {
        lock (_settingsLock) (_beam, _cloudSeconds) = (beam, cloudSeconds);
    }

    internal void SetWaterEnvironment(Rid environment, bool submerged)
    {
        lock (_settingsLock)
        {
            if (submerged) _waterEnvironments.Add(environment);
            else _waterEnvironments.Remove(environment);
        }
    }
    internal bool PaintEnabled { get; private set; } = true;

    internal void SetPaintEnabled(bool enabled)
    {
        lock (_settingsLock) PaintEnabled = enabled;
    }

    internal void StormFrame(Vector3 strike, float shadow, float bleach, float ring, float pressure)
    {
        lock (_settingsLock)
        {
            _strike = strike;
            _storm = new(shadow, bleach, ring >= 0 ? 1 + ring : 0, pressure);
        }
    }
    private static readonly int BrushSlot = OilPaintProfile.PushDialKeys.Length + 1;
    private static readonly int StrengthSlot = Array.IndexOf(OilPaintProfile.PushDialKeys, "strength");
    private static readonly int RadiusSlot = Array.IndexOf(OilPaintProfile.PushDialKeys, "radius");
    private static readonly int DepthGuardSlot = Array.IndexOf(OilPaintProfile.PushDialKeys, "depth_guard");

    public OilPaintEffect()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
        AccessResolvedColor = true;
        AccessResolvedDepth = true;
    }

    public void Apply(OilPaintProfile profile, float split)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!(split >= 0.0f && split <= 1.0f))
            throw new InvalidOperationException("The comparison divider must be inside the viewport.");
        var snapshot = profile.Pack(split);
        lock (_settingsLock) (_settings, _usesDepthBrush) = (snapshot, profile.UsesDepthBrush);
    }

    public override void _RenderCallback(int _stage, RenderData data)
    {
        if (!EnsurePipeline()) return;
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        var size = buffers.GetInternalSize();
        if (size.X == 0 || size.Y == 0)
            return;
        using var camera = data.GetRenderSceneData();
        var (settings, beam, cloudSeconds, finish, brush) = FrameConstants(camera.GetCamProjection(), camera.GetCamTransform(), size.Y, data.GetEnvironment());
        bool paint = settings[StrengthSlot] > 0.0f || settings[^6] != 0 || settings[^5] != 0;
        int radius = (int)settings[BrushSlot];
        bool kuwahara = settings[StrengthSlot] > 0f && radius >= 0;
        ReclaimUnusedScratch(buffers, paint, kuwahara, brush.Enabled, radius);
        if (!paint && !beam.Active && finish.NightAdaptation <= 0)
            return;
        for (int view = 0; view < buffers.GetViewCount(); view++)
        {
            // The snapshot and neighborhood statistics both need the shaft-lit scene.
            var lens = _gpu.Offshore.PrepareView(buffers, camera, (uint)view, beam, cloudSeconds);
            var source = paint ? SceneCopy(buffers, size) : buffers.GetDepthLayer((uint)view, false);
            var specular = BindFinishForView(buffers, view, finish, brush);
            DrawView(buffers, view, source, size, settings, lens, paint, specular, brush, kuwahara);
        }
    }

    private static void ReclaimUnusedScratch(RenderSceneBuffersRD buffers, bool paint, bool kuwahara, bool fineBrush, int radius)
    {
        if (!paint && buffers.HasTexture(Context, Source)) buffers.ClearContext(Context);
        if (!kuwahara && buffers.HasTexture(CoarseContext, MomentColor)) buffers.ClearContext(CoarseContext);
        if (!fineBrush && buffers.HasTexture(FineContext, MomentColor)) buffers.ClearContext(FineContext);
        if ((!kuwahara || radius <= TileRadiusLimit) && buffers.HasTexture(StripContext, MomentColor))
            buffers.ClearContext(StripContext);
    }

    private bool EnsurePipeline()
    {
        if (_failed) return false;
        if (_gpu.Main.Pipeline.IsValid) return true;
        _failed = true;
        if (!_gpu.Prepare(Program, Copy))
        {
            GD.PushError("Unable to initialize the oil paint compute pipeline.");
            return false;
        }
        _failed = false;
        return true;
    }

    internal static int KuwaharaRadius(float referenceRadius, int renderHeight) => Mathf.Min(MaximumKuwaharaRadius,
        Mathf.FloorToInt(referenceRadius * renderHeight / OilPaintProfile.BrushReferenceHeight + 0.5f));

    private Rid SceneCopy(RenderSceneBuffersRD buffers, Vector2I size)
    {
        if (buffers.HasTexture(Context, Source))
            return buffers.GetTexture(Context, Source);
        return buffers.CreateTexture(Context, Source, RenderingDevice.DataFormat.R16G16B16A16Sfloat, (uint)CopyUsage, RenderingDevice.TextureSamples.Samples1, size, (uint)1, (uint)1, false, false);
    }

    private static float Pair(float lo, float hi) => BitConverter.Int32BitsToSingle(
        BitConverter.HalfToUInt16Bits((Half)lo) | (BitConverter.HalfToUInt16Bits((Half)hi) << 16));

    private static int BrushCode(OilPaintProfile.Algorithm algorithm, float radius, int height) => algorithm switch
    {
        OilPaintProfile.Algorithm.Kuwahara => KuwaharaRadius(radius, height),
        OilPaintProfile.Algorithm.Directional => DirectionalBrush,
        OilPaintProfile.Algorithm.SurfacePigment => SurfacePigmentBrush,
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm))
    };

    private (float[] Settings, OffshoreBeam Beam, float CloudSeconds, OilPaintFinishParameters Finish, OilPaintBrushTransition Brush)
        FrameConstants(Projection camera, Transform3D pose, int height, Rid environment)
    {
        var inverse = camera.Inverse();
        lock (_settingsLock)
        {
            float[] frame = [.. _settings, inverse.Z.Z, inverse.W.Z, inverse.Z.W, inverse.W.W];
            frame[BrushSlot] = BrushCode((OilPaintProfile.Algorithm)frame[BrushSlot], frame[RadiusSlot], height);
            if (!PaintEnabled) frame[StrengthSlot] = 0;
            var brush = GetBrushTransition((int)frame[BrushSlot], height, frame[StrengthSlot]);
            // The submerged view uses light and scattering from its own optical pass.
            if (_waterEnvironments.Contains(environment)) return (frame, default, _cloudSeconds, FinishConstants() with { NightAdaptation = 0 }, brush);
            if (_storm.X > 0)
            {
                var light = pose.AffineInverse() * _strike;
                frame[^7] = Pair(light.X * camera.X.X, -light.Y * Mathf.Abs(camera.Y.Y));
                frame[^6] = Pair(-light.Z, _storm.X);
            }
            frame[^5] = Pair(_storm.Y, _storm.Z > 0 ? _storm.Z + Mathf.Round(_storm.W * 8) * 2 : 0);
            return (frame, _beam, _cloudSeconds, FinishConstants(), brush);
        }
    }

    private OilPaintBrushTransition GetBrushTransition(int radius, int height, float strength)
    {
        if (!_usesDepthBrush || strength <= 0 || radius <= 0) return default;
        int fineRadius = KuwaharaRadius(FineBrushReferenceRadius, height);
        return fineRadius < radius ? new(fineRadius, FineBrushReferenceRadius, FineBrushStartMetres, FineBrushEndMetres) : default;
    }

    private void DrawView(RenderSceneBuffersRD buffers, int view, Rid source, Vector2I size, float[] parameters,
        Rid lens, bool paint, Rid specular, OilPaintBrushTransition brush, bool kuwahara)
    {
        var target = buffers.GetColorLayer((uint)view, false);
        var groups = new Vector2I(Mathf.CeilToInt((float)size.X / LocalSize), Mathf.CeilToInt((float)size.Y / LocalSize));
        var depth = buffers.GetDepthLayer((uint)view, false);
        int radius = (int)parameters[BrushSlot];
        if (paint && (!kuwahara || radius > TileRadiusLimit)) CopyFrame(target, source, groups);
        Godot.Collections.Array<Rid> inputs = [source, depth];
        var (boxes, fineBoxes) = kuwahara
            ? MeasureWindows(buffers, target, inputs, size, radius, parameters[^4..], brush, parameters[DepthGuardSlot] > 0)
            : (inputs, inputs);
        var bindings = Bindings(source, depth, target, boxes, fineBoxes, specular);
        Dispatch(_gpu.Main.Pipeline, bindings, groups, System.Runtime.InteropServices.MemoryMarshal.AsBytes(parameters.AsSpan()).ToArray(), lens);
    }

    private void CopyFrame(Rid target, Rid source, Vector2I groups)
    {
        var snapshot = UniformSetCacheRD.GetCache(_gpu.Copy.Shader, 0, [Storage(0, target), Storage(1, source)]);
        Dispatch(_gpu.Copy.Pipeline, snapshot, groups, Array.Empty<byte>());
    }

    private (Godot.Collections.Array<Rid> Coarse, Godot.Collections.Array<Rid> Fine) MeasureWindows(RenderSceneBuffersRD buffers,
        Rid target, Godot.Collections.Array<Rid> inputs, Vector2I size, int radius, float[] projection, OilPaintBrushTransition brush, bool keepDepth)
    {
        if (brush.Enabled && radius <= TileRadiusLimit)
            return MeasurePairedRegions(buffers, target, inputs, size, radius, projection, brush, keepDepth);
        var boxes = MeasureRegions(buffers, target, inputs, size, radius, projection);
        var fine = brush.Enabled ? MeasureRegions(buffers, target, inputs, size, brush.Radius, projection, brush.End) : boxes;
        return (boxes, fine);
    }

    private (Godot.Collections.Array<Rid> Coarse, Godot.Collections.Array<Rid> Fine) MeasurePairedRegions(RenderSceneBuffersRD buffers,
        Rid target, Godot.Collections.Array<Rid> inputs, Vector2I size, int radius, float[] projection, OilPaintBrushTransition brush, bool keepDepth)
    {
        var kernel = _gpu.PreparePairedMoments(PairedMoments);
        int padding = KuwaharaRadius(OilPaintProfile.MaximumBrushRadius, size.Y);
        var boxes = MomentTextures(buffers, CoarseContext, size + Vector2I.One * padding);
        var fine = MomentTextures(buffers, FineContext, size + Vector2I.One * brush.Radius);
        var uniforms = UniformSetCacheRD.GetCache(kernel.Shader, 0, [Storage(0, target), Sampled(1, _gpu.Nearest, inputs[1]),
            Storage(2, boxes[0]), Storage(3, boxes[1]), Storage(4, inputs[0]), Storage(5, fine[0]), Storage(6, fine[1])]);
        ReduceTile(kernel.Pipeline, uniforms, size, radius, projection, brush.End, [brush.Radius, keepDepth ? 1 : 0, 0, 0]);
        return (boxes, fine);
    }

    private Godot.Collections.Array<Rid> MeasureRegions(RenderSceneBuffersRD buffers, Rid target, Godot.Collections.Array<Rid> inputs,
        Vector2I size, int radius, float[] projection, float fineDepthLimit = 0)
    {
        bool tile = radius <= TileRadiusLimit;
        var kernel = tile ? _gpu.PrepareTileMoments(TileMoments) : _gpu.PrepareStripMoments(Moments);
        int padding = KuwaharaRadius(OilPaintProfile.MaximumBrushRadius, size.Y);
        var boxes = fineDepthLimit > 0 ? MomentTextures(buffers, FineContext, size + Vector2I.One * radius)
            : MomentTextures(buffers, CoarseContext, size + Vector2I.One * padding);
        if (tile)
        {
            var uniforms = UniformSetCacheRD.GetCache(kernel.Shader, 0, [Storage(0, target), Sampled(1, _gpu.Nearest, inputs[1]),
                Storage(2, boxes[0]), Storage(3, boxes[1]), Storage(4, inputs[0])]);
            ReduceTile(kernel.Pipeline, uniforms, size, radius, projection, fineDepthLimit);
            return boxes;
        }
        var rows = MomentTextures(buffers, StripContext, size + new Vector2I(padding, 0));
        Reduce(kernel, Axis.Horizontal, inputs, rows, size, radius, projection);
        Reduce(kernel, Axis.Vertical, rows, boxes, size, radius, projection);
        return boxes;
    }

    private static Godot.Collections.Array<Rid> MomentTextures(RenderSceneBuffersRD buffers, StringName context, Vector2I size)
    {
        if (!buffers.HasTexture(context, MomentColor))
        {
            buffers.CreateTexture(context, MomentColor, RenderingDevice.DataFormat.R32G32B32A32Sfloat, (uint)CopyUsage, RenderingDevice.TextureSamples.Samples1, size, 1, 1, false, false);
            buffers.CreateTexture(context, MomentDepth, RenderingDevice.DataFormat.R16G16Sfloat, (uint)CopyUsage, RenderingDevice.TextureSamples.Samples1, size, 1, 1, false, false);
        }
        return [buffers.GetTexture(context, MomentColor), buffers.GetTexture(context, MomentDepth)];
    }

    private void Reduce(OilPaintGpu.Kernel kernel, Axis axis, Godot.Collections.Array<Rid> inputs, Godot.Collections.Array<Rid> outputs, Vector2I size, int radius, float[] projection)
    {
        var uniforms = UniformSetCacheRD.GetCache(kernel.Shader, 0,
            [Sampled(0, _gpu.Nearest, inputs[0]), Sampled(1, _gpu.Nearest, inputs[1]), Storage(2, outputs[0]), Storage(3, outputs[1])]);
        float[] constants = [size.X, size.Y, radius, (float)axis, .. projection];
        var tiles = new Vector2I(Mathf.CeilToInt((float)(size.X + radius) / StripeLanes), size.Y);
        if (axis == Axis.Vertical)
        {
            tiles = new Vector2I(Mathf.CeilToInt((float)(size.Y + radius) / StripeLanes), size.X + radius);
        }
        Dispatch(kernel.Pipeline, uniforms, tiles, System.Runtime.InteropServices.MemoryMarshal.AsBytes(constants.AsSpan()).ToArray());
    }

    private void ReduceTile(Rid pipeline, Rid uniforms, Vector2I size, int radius, float[] projection, float fineDepthLimit,
        ReadOnlySpan<int> fineWindow = default)
    {
        var extent = size + Vector2I.One * radius;
        var groups = (extent + MomentTile - Vector2I.One) / MomentTile;
        int[] window = [size.X, size.Y, radius, BitConverter.SingleToInt32Bits(fineDepthLimit)];
        byte[] constants = [.. System.Runtime.InteropServices.MemoryMarshal.AsBytes(window.AsSpan()),
            .. System.Runtime.InteropServices.MemoryMarshal.AsBytes(projection.AsSpan()),
            .. System.Runtime.InteropServices.MemoryMarshal.AsBytes(fineWindow)];
        Dispatch(pipeline, uniforms, groups, constants);
    }

    private void Dispatch(Rid pipeline, Rid uniforms, Vector2I groups, byte[] constants, Rid lens = default)
    {
        var commands = _gpu.Device.ComputeListBegin();
        _gpu.Device.ComputeListBindComputePipeline(commands, pipeline);
        _gpu.Device.ComputeListBindUniformSet(commands, uniforms, (uint)0);
        if (lens.IsValid) _gpu.Device.ComputeListBindUniformSet(commands, lens, 1);
        if (constants.Length != 0)
        {
            _gpu.Device.ComputeListSetPushConstant(commands, constants, (uint)constants.Length);
        }
        _gpu.Device.ComputeListDispatch(commands, (uint)groups.X, (uint)groups.Y, (uint)1);
        _gpu.Device.ComputeListEnd();
    }

    private Rid Bindings(Rid source, Rid depth, Rid target, Godot.Collections.Array<Rid> boxes,
        Godot.Collections.Array<Rid> fineBoxes, Rid specular)
    {
        const int specularBinding = 7;
        var brush = RenderingServer.TextureGetRdTexture(Brush.GetRid());
        Godot.Collections.Array<RDUniform> bindings = new() { Sampled(0, _gpu.Linear, source), Sampled(1, _gpu.Nearest, depth), Sampled(2, _gpu.Repeat, brush) };
        bindings.Add(Storage(3, target));
        bindings.Add(Sampled(4, _gpu.Nearest, boxes[0]));
        bindings.Add(Sampled(5, _gpu.Nearest, boxes[1]));
        bindings.Add(FinishBinding(_gpu.Finish));
        bindings.Add(Sampled(specularBinding, _gpu.Nearest, specular.IsValid ? specular : depth));
        bindings.Add(Sampled(8, _gpu.Nearest, fineBoxes[0]));
        bindings.Add(Sampled(9, _gpu.Nearest, fineBoxes[1]));
        return UniformSetCacheRD.GetCache(_gpu.Main.Shader, (uint)0, bindings);
    }

    private static RDUniform FinishBinding(Rid buffer)
    {
        const int finishBinding = 6;
        var uniform = new RDUniform { UniformType = RenderingDevice.UniformType.UniformBuffer, Binding = finishBinding };
        uniform.AddId(buffer);
        return uniform;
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
        if (what == NotificationPredelete && GodotObject.IsInstanceValid(_gpu.Device)) _gpu.ReleaseOnRenderThread();
    }

    internal void ReleaseOnRenderThread() => _gpu.ReleaseOnRenderThread();
}
