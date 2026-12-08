using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Binding = OilPaintGpu.Binding;
using UniformPass = OilPaintGpu.UniformPass;
using WindowPass = OilPaintGpu.WindowPass;
using WindowTextures = OilPaintGpu.WindowTextures;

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
    private static readonly RDShaderFile ColorMoments = GD.Load<RDShaderFile>("res://world/materials/oil_paint/quadrant_color.glsl");
    public static readonly Texture2D Brush = GD.Load<Texture2D>("res://world/materials/impasto.png");
    public const string Context = "watcher_oil_paint";
    public const string Source = "scene_copy";
    private static readonly StringName CopyContext = Context, SceneSnapshot = Source;
    private static readonly MomentTarget CoarseTarget = new(Context + "_coarse", Context + "_coarse_depth");
    private static readonly MomentTarget FineTarget = new(Context + "_fine", Context + "_fine_depth");
    private static readonly MomentTarget StripTarget = new(Context + "_strip", Context + "_strip_depth");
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
    private readonly float[] _frame;
    private bool _usesDepthBrush;
    private bool _failed;
    private Vector3 _strike;
    private Vector4 _storm;
    private OffshoreBeam _beam;

    private readonly record struct SceneTextures(Rid Target, Rid Source, Rid Depth);

    private readonly record struct MomentTarget(StringName ColorContext, StringName DepthContext)
    {
        internal WindowTextures Get(RenderSceneBuffersRD buffers, Vector2I size, bool keepDepth) => new(
            Texture(buffers, ColorContext, MomentColor, size, RenderingDevice.DataFormat.R32G32B32A32Sfloat),
            keepDepth ? Texture(buffers, DepthContext, MomentDepth, size, RenderingDevice.DataFormat.R16G16Sfloat) : default);

        internal void Reclaim(RenderSceneBuffersRD buffers, bool needed, bool keepDepth)
        {
            if (!needed) ClearTexture(buffers, ColorContext, MomentColor);
            if (!needed || !keepDepth) ClearTexture(buffers, DepthContext, MomentDepth);
        }
    }

    internal void PublishBeam(OffshoreBeam beam)
    {
        lock (_settingsLock) _beam = beam;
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
        _frame = new float[_settings.Length + 4];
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
        var (beam, finish, brush) = FrameConstants(camera.GetCamProjection(), camera.GetCamTransform(), size.Y, data.GetEnvironment());
        bool paint = _frame[StrengthSlot] > 0f || _frame[^6] != 0 || _frame[^5] != 0;
        int radius = (int)_frame[BrushSlot];
        bool kuwahara = _frame[StrengthSlot] > 0f && radius >= 0;
        bool keepDepth = kuwahara && _frame[DepthGuardSlot] > 0f;
        ReclaimUnusedScratch(buffers, paint, kuwahara, brush.Enabled, radius, keepDepth);
        if (!beam.Active) OffshoreBeamGpu.ClearShaft(buffers);
        if (!paint && !beam.Active && finish.NightAdaptation <= 0)
            return;
        var snapshot = paint ? Texture(buffers, CopyContext, SceneSnapshot, size, RenderingDevice.DataFormat.R16G16B16A16Sfloat) : default;
        uint views = buffers.GetViewCount();
        for (uint view = 0; view < views; view++)
        {
            // The snapshot and neighborhood statistics both need the shaft-lit scene.
            var lens = _gpu.Offshore.PrepareView(buffers, camera, view, beam);
            var depth = buffers.GetDepthLayer(view, false);
            var scene = new SceneTextures(buffers.GetColorLayer(view, false), paint ? snapshot : depth, depth);
            var specular = BindFinishForView(buffers, (int)view, finish, brush);
            DrawView(buffers, scene, size, lens, paint, specular, brush, kuwahara, keepDepth);
        }
    }

    private static void ReclaimUnusedScratch(RenderSceneBuffersRD buffers, bool paint, bool kuwahara, bool fineBrush,
        int radius, bool keepDepth)
    {
        if (!paint) ClearTexture(buffers, CopyContext, SceneSnapshot);
        CoarseTarget.Reclaim(buffers, kuwahara, keepDepth);
        FineTarget.Reclaim(buffers, fineBrush, keepDepth);
        StripTarget.Reclaim(buffers, kuwahara && radius > TileRadiusLimit, keepDepth);
    }

    private static void ClearTexture(RenderSceneBuffersRD buffers, StringName context, StringName name)
    {
        if (buffers.HasTexture(context, name)) buffers.ClearContext(context);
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

    private static Rid Texture(RenderSceneBuffersRD buffers, StringName context, StringName name, Vector2I size,
        RenderingDevice.DataFormat format)
    {
        if (buffers.HasTexture(context, name)) return buffers.GetTexture(context, name);
        var texture = buffers.CreateTexture(context, name, format, (uint)CopyUsage,
            RenderingDevice.TextureSamples.Samples1, size, 1, 1, false, false);
        return texture.IsValid ? texture : throw new InvalidOperationException($"Cannot allocate oil paint texture {context}/{name}.");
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

    private (OffshoreBeam Beam, OilPaintFinishParameters Finish, OilPaintBrushTransition Brush)
        FrameConstants(Projection camera, Transform3D pose, int height, Rid environment)
    {
        var inverse = camera.Inverse();
        lock (_settingsLock)
        {
            _settings.AsSpan().CopyTo(_frame);
            _frame[^4] = inverse.Z.Z;
            _frame[^3] = inverse.W.Z;
            _frame[^2] = inverse.Z.W;
            _frame[^1] = inverse.W.W;
            _frame[BrushSlot] = BrushCode((OilPaintProfile.Algorithm)_frame[BrushSlot], _frame[RadiusSlot], height);
            if (!PaintEnabled) _frame[StrengthSlot] = 0;
            var brush = GetBrushTransition((int)_frame[BrushSlot], height, _frame[StrengthSlot]);
            // The submerged view uses light and scattering from its own optical pass.
            if (_waterEnvironments.Contains(environment)) return (default, FinishConstants() with { NightAdaptation = 0 }, brush);
            if (_storm.X > 0)
            {
                var light = pose.AffineInverse() * _strike;
                _frame[^7] = Pair(light.X * camera.X.X, -light.Y * Mathf.Abs(camera.Y.Y));
                _frame[^6] = Pair(-light.Z, _storm.X);
            }
            _frame[^5] = Pair(_storm.Y, _storm.Z > 0 ? _storm.Z + Mathf.Round(_storm.W * 8) * 2 : 0);
            return (_beam, FinishConstants(), brush);
        }
    }

    private OilPaintBrushTransition GetBrushTransition(int radius, int height, float strength)
    {
        if (!_usesDepthBrush || strength <= 0 || radius <= 0) return default;
        int fineRadius = KuwaharaRadius(FineBrushReferenceRadius, height);
        return fineRadius < radius ? new(fineRadius, FineBrushReferenceRadius, FineBrushStartMetres, FineBrushEndMetres) : default;
    }

    private void DrawView(RenderSceneBuffersRD buffers, SceneTextures scene, Vector2I size, Rid lens, bool paint,
        Rid specular, OilPaintBrushTransition brush, bool kuwahara, bool keepDepth)
    {
        var groups = (size + Vector2I.One * (LocalSize - 1)) / LocalSize;
        var inputs = new WindowTextures(scene.Source, scene.Depth);
        int radius = (int)_frame[BrushSlot];
        if (paint && (!kuwahara || radius > TileRadiusLimit)) CopyFrame(scene, groups);
        var (boxes, fine) = kuwahara
            ? MeasureWindows(buffers, scene, size, radius, brush, keepDepth)
            : (inputs, inputs);
        var uniforms = PaintBindings(scene, boxes, fine, specular);
        Dispatch(_gpu.Main.Pipeline, uniforms, groups, MemoryMarshal.AsBytes(_frame.AsSpan()), lens);
    }

    private void CopyFrame(SceneTextures scene, Vector2I groups)
    {
        var set = _gpu.Uniforms(UniformPass.Copy, _gpu.Copy.Shader, stackalloc Binding[]
            { Binding.Image(0, scene.Target), Binding.Image(1, scene.Source) });
        Dispatch(_gpu.Copy.Pipeline, set, groups);
    }

    private (WindowTextures Coarse, WindowTextures Fine) MeasureWindows(RenderSceneBuffersRD buffers,
        SceneTextures scene, Vector2I size, int radius, OilPaintBrushTransition brush, bool keepDepth)
    {
        int padding = KuwaharaRadius(OilPaintProfile.MaximumBrushRadius, size.Y);
        var boxes = CoarseTarget.Get(buffers, size + Vector2I.One * padding, keepDepth);
        var fine = brush.Enabled ? FineTarget.Get(buffers, size + Vector2I.One * brush.Radius, keepDepth) : boxes;
        if (radius <= TileRadiusLimit)
        {
            ReduceTile(scene, boxes, size, radius, keepDepth, fine, brush);
            return (boxes, fine);
        }

        ReduceStrips(buffers, scene, boxes, size, radius, padding, keepDepth);
        if (brush.Enabled)
        {
            if (brush.Radius <= TileRadiusLimit)
                ReduceTile(scene, fine, size, brush.Radius, keepDepth, fineDepthLimit: brush.End);
            else
                ReduceStrips(buffers, scene, fine, size, brush.Radius, padding, keepDepth);
        }
        return (boxes, fine);
    }

    private void ReduceStrips(RenderSceneBuffersRD buffers, SceneTextures scene, WindowTextures boxes, Vector2I size,
        int radius, int padding, bool keepDepth)
    {
        var rows = StripTarget.Get(buffers, size + new Vector2I(padding, 0), keepDepth);
        var kernel = _gpu.PrepareMoments(keepDepth ? Moments : ColorMoments, WindowPass.Strip, keepDepth);
        ReduceStrip(kernel, Axis.Horizontal, new(scene.Source, scene.Depth), rows, size, radius, keepDepth);
        ReduceStrip(kernel, Axis.Vertical, rows, boxes, size, radius, keepDepth);
    }

    private void ReduceStrip(OilPaintGpu.Kernel kernel, Axis axis, WindowTextures inputs, WindowTextures outputs,
        Vector2I size, int radius, bool keepDepth)
    {
        bool horizontal = axis == Axis.Horizontal;
        var pass = horizontal ? UniformPass.StripHorizontal : UniformPass.StripVertical;
        ReadOnlySpan<Binding> bindings = stackalloc Binding[]
        {
            Binding.Sampled(0, _gpu.Nearest, inputs.Color), Binding.Image(2, outputs.Color),
            Binding.Sampled(1, _gpu.Nearest, inputs.Depth), Binding.Image(3, outputs.Depth),
        };
        var uniforms = _gpu.Uniforms(pass, kernel.Shader, keepDepth ? bindings : bindings[..2]);
        Span<float> constants = stackalloc float[8];
        constants[0] = size.X;
        constants[1] = size.Y;
        constants[2] = radius;
        constants[3] = (float)axis;
        _frame.AsSpan(^4).CopyTo(constants[4..]);
        var groups = horizontal
            ? new Vector2I((size.X + radius + StripeLanes - 1) / StripeLanes, size.Y)
            : new Vector2I((size.Y + radius + StripeLanes - 1) / StripeLanes, size.X + radius);
        Dispatch(kernel.Pipeline, uniforms, groups, MemoryMarshal.AsBytes(constants));
    }

    private void ReduceTile(SceneTextures scene, WindowTextures boxes, Vector2I size, int radius, bool keepDepth,
        WindowTextures fine = default, OilPaintBrushTransition brush = default, float fineDepthLimit = 0)
    {
        bool paired = brush.Enabled;
        var kernel = _gpu.PrepareMoments(keepDepth ? (paired ? PairedMoments : TileMoments) : ColorMoments,
            paired ? WindowPass.Paired : WindowPass.Tile, keepDepth);
        var uniforms = TileBindings(kernel.Shader, scene, boxes, fine, paired, keepDepth);
        var groups = (size + Vector2I.One * radius + MomentTile - Vector2I.One) / MomentTile;
        Span<int> constants = stackalloc int[12];
        constants[0] = size.X;
        constants[1] = size.Y;
        constants[2] = radius;
        constants[3] = BitConverter.SingleToInt32Bits(paired ? brush.End : fineDepthLimit);
        _frame.AsSpan(^4).CopyTo(MemoryMarshal.Cast<int, float>(constants[4..8]));
        constants[8] = brush.Radius;
        constants[9] = keepDepth ? 1 : 0;
        constants[10] = constants[11] = 0;
        Dispatch(kernel.Pipeline, uniforms, groups, MemoryMarshal.AsBytes(paired ? constants : constants[..8]));
    }

    private Rid TileBindings(Rid shader, SceneTextures scene, WindowTextures boxes, WindowTextures fine, bool paired, bool keepDepth)
    {
        Span<Binding> bindings = stackalloc Binding[7];
        bindings[0] = Binding.Image(0, scene.Target);
        bindings[1] = Binding.Sampled(1, _gpu.Nearest, scene.Depth);
        bindings[2] = Binding.Image(2, boxes.Color);
        bindings[3] = Binding.Image(4, scene.Source);
        int count = 4;
        if (keepDepth) bindings[count++] = Binding.Image(3, boxes.Depth);
        if (paired)
        {
            bindings[count++] = Binding.Image(5, fine.Color);
            if (keepDepth) bindings[count++] = Binding.Image(6, fine.Depth);
        }
        return _gpu.Uniforms(paired ? UniformPass.Paired : UniformPass.Tile, shader, bindings[..count]);
    }

    private Rid PaintBindings(SceneTextures scene, WindowTextures boxes, WindowTextures fine, Rid specular)
    {
        var brush = RenderingServer.TextureGetRdTexture(Brush.GetRid());
        return _gpu.Uniforms(UniformPass.Paint, _gpu.Main.Shader, stackalloc Binding[]
        {
            Binding.Sampled(0, _gpu.Linear, scene.Source), Binding.Sampled(1, _gpu.Nearest, scene.Depth),
            Binding.Sampled(2, _gpu.Repeat, brush), Binding.Image(3, scene.Target),
            Binding.Sampled(4, _gpu.Nearest, boxes.Color),
            Binding.Sampled(5, _gpu.Nearest, boxes.Depth.IsValid ? boxes.Depth : scene.Depth),
            Binding.Buffer(6, _gpu.Finish), Binding.Sampled(7, _gpu.Nearest, specular.IsValid ? specular : scene.Depth),
            Binding.Sampled(8, _gpu.Nearest, fine.Color),
            Binding.Sampled(9, _gpu.Nearest, fine.Depth.IsValid ? fine.Depth : scene.Depth),
        });
    }

    private void Dispatch(Rid pipeline, Rid uniforms, Vector2I groups, ReadOnlySpan<byte> constants = default, Rid lens = default)
    {
        var device = _gpu.Device;
        var commands = device.ComputeListBegin();
        device.ComputeListBindComputePipeline(commands, pipeline);
        device.ComputeListBindUniformSet(commands, uniforms, 0);
        if (lens.IsValid) device.ComputeListBindUniformSet(commands, lens, 1);
        if (!constants.IsEmpty) device.ComputeListSetPushConstant(commands, constants, (uint)constants.Length);
        device.ComputeListDispatch(commands, (uint)groups.X, (uint)groups.Y, 1);
        device.ComputeListEnd();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete && GodotObject.IsInstanceValid(_gpu.Device)) _gpu.ReleaseOnRenderThread();
    }

    internal void ReleaseOnRenderThread() => _gpu.ReleaseOnRenderThread();
}
