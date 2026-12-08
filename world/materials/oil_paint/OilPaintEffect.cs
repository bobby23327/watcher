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
    public static readonly RDShaderFile Program = GD.Load<RDShaderFile>("res://world/materials/oil_paint/oil_paint.glsl");
    public static readonly RDShaderFile Copy = GD.Load<RDShaderFile>("res://world/materials/oil_paint/copy_scene.glsl");
    private static readonly RDShaderFile BandedMoments = GD.Load<RDShaderFile>("res://world/materials/oil_paint/quadrant_bands.glsl");
    private static readonly RDShaderFile TileMoments = GD.Load<RDShaderFile>("res://world/materials/oil_paint/quadrant_tile.glsl");
    private static readonly RDShaderFile PairedMoments = GD.Load<RDShaderFile>("res://world/materials/oil_paint/quadrant_pair.glsl");
    private static readonly RDShaderFile ColorMoments = GD.Load<RDShaderFile>("res://world/materials/oil_paint/quadrant_color.glsl");
    public static readonly Texture2D Brush = GD.Load<Texture2D>("res://world/materials/impasto.png");
    public const string Context = "watcher_oil_paint";
    public const string Source = "scene_copy";
    private static readonly StringName CopyContext = Context, SceneSnapshot = Source;
    private static readonly StringName RenderBuffers = "render_buffers", BackBuffer = "blur_0";
    private static readonly MomentTarget CoarseTarget = new(Context + "_coarse", Context + "_coarse_depth");
    private static readonly MomentTarget FineTarget = new(Context + "_fine", Context + "_fine_depth");
    private static readonly MomentTarget StripTarget = new(Context + "_strip", Context + "_strip_depth");
    private static readonly MomentTarget FineStripTarget = new(Context + "_fine_strip", Context + "_fine_strip_depth");
    private static readonly StringName MomentColor = "color";
    private static readonly StringName MomentDepth = "depth";
    public const int LocalSize = 8;
    public const int StripeLanes = 64;
    private const int MaximumKuwaharaRenderHeight = 2160;
    private const int MaximumKuwaharaRadius = OilPaintProfile.MaximumBrushRadius * MaximumKuwaharaRenderHeight / OilPaintProfile.BrushReferenceHeight;
    private const int DirectionalBrush = -1;
    private const int SurfacePigmentBrush = -2;
    private const int DepthTileRadiusLimit = 10;
    private const int ColorTileRadiusLimit = 12;
    private const int VerticalTileRadiusLimit = 32;
    private const int MaximumBandRows = 128;
    // The RTX 4060 exposes 24 MiB of L2, leaving room for scene inputs beyond the scratch textures.
    private const int ScratchBudgetBytes = 23 * 1024 * 1024;
    private const int PigmentMomentBytes = 4 * sizeof(float);
    private const int DepthIntervalBytes = 2 * sizeof(ushort);
    private const RenderingDevice.DataFormat SnapshotFormat = RenderingDevice.DataFormat.R16G16B16A16Sfloat;
    private const float FineBrushReferenceRadius = 2f;
    private const float FineBrushStartMetres = 2f;
    private const float FineBrushEndMetres = 11f;
    private static readonly Vector2I MomentTile = new(16, 8);
    private static readonly Vector2I VerticalTile = new(16, 16);
    private static readonly Vector2I WideVerticalTile = new(8, 16);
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
    private readonly record struct PaintBand(int Start, int End)
    {
        internal int Rows => End - Start;
    }

    private readonly record struct BandScratch(int Radius, WindowTextures Moments, WindowTextures Ring, int RingRows);
    private readonly record struct WindowPlan(Vector2I Size, int Radius, OilPaintBrushTransition Brush, bool KeepDepth)
    {
        internal int TexelBytes => PigmentMomentBytes + (KeepDepth ? DepthIntervalBytes : 0);
        internal bool Strips => Radius > TileRadiusLimit(KeepDepth);
        internal bool FineStrips => Brush.Enabled && Brush.Radius > TileRadiusLimit(KeepDepth);
        internal bool Banded => Strips || ((KeepDepth || Brush.Enabled) && FullBytes > ScratchBudgetBytes);

        private long FullBytes => TexelBytes * (WindowArea(Radius) + (Brush.Enabled ? WindowArea(Brush.Radius) : 0));
        private long WindowArea(int r) => (Size.X + r) * (long)(Size.Y + r);
    }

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
        int radius = _frame[StrengthSlot] > 0f ? (int)_frame[BrushSlot] : DirectionalBrush;
        var windows = new WindowPlan(size, radius, brush, radius >= 0 && _frame[DepthGuardSlot] > 0f);
        ReclaimUnusedScratch(buffers, windows);
        if (!beam.Active) OffshoreBeamGpu.ClearShaft(buffers);
        bool borrowSnapshot = paint && CanBorrowSnapshot(buffers, size);
        if (!paint || borrowSnapshot) ClearTexture(buffers, CopyContext, SceneSnapshot);
        if (!paint && !beam.Active && finish.NightAdaptation <= 0)
            return;
        var snapshot = paint && !borrowSnapshot ? Texture(buffers, CopyContext, SceneSnapshot, size, SnapshotFormat) : default;
        DrawViews(buffers, camera, windows, beam, finish, paint, borrowSnapshot, snapshot);
    }

    private void DrawViews(RenderSceneBuffersRD buffers, RenderSceneData camera, WindowPlan windows,
        OffshoreBeam beam, OilPaintFinishParameters finish, bool paint, bool borrowSnapshot, Rid snapshot)
    {
        uint views = buffers.GetViewCount();
        for (uint view = 0; view < views; view++)
        {
            // The snapshot and neighborhood statistics both need the shaft-lit scene.
            var lens = _gpu.Offshore.PrepareView(buffers, camera, view, beam);
            var depth = buffers.GetDepthLayer(view, false);
            var source = borrowSnapshot ? buffers.GetTextureSlice(RenderBuffers, BackBuffer, view, 0, 1, 1) : snapshot;
            var scene = new SceneTextures(buffers.GetColorLayer(view, false), paint ? source : depth, depth);
            var specular = BindFinishForView(buffers, (int)view, finish, windows.Brush);
            DrawView(buffers, scene, windows, lens, paint, specular);
        }
    }

    private static int TileRadiusLimit(bool keepDepth) => keepDepth ? DepthTileRadiusLimit : ColorTileRadiusLimit;

    private static void ReclaimUnusedScratch(RenderSceneBuffersRD buffers, WindowPlan windows)
    {
        CoarseTarget.Reclaim(buffers, windows.Radius >= 0, windows.KeepDepth);
        FineTarget.Reclaim(buffers, windows.Brush.Enabled, windows.KeepDepth);
        StripTarget.Reclaim(buffers, windows.Strips, windows.KeepDepth);
        FineStripTarget.Reclaim(buffers, windows.FineStrips, windows.KeepDepth);
    }

    private static bool CanBorrowSnapshot(RenderSceneBuffersRD buffers, Vector2I size)
    {
        if (!buffers.HasTexture(RenderBuffers, BackBuffer)) return false;
        // Transparent draws have finished sampling blur_0. Subsequent engine post-processing initializes its own inputs.
        using var format = buffers.GetTextureFormat(RenderBuffers, BackBuffer);
        return format.Format == SnapshotFormat && format.Samples == RenderingDevice.TextureSamples.Samples1
            && format.Width == size.X && format.Height == size.Y && format.ArrayLayers == buffers.GetViewCount()
            && (format.UsageBits & CopyUsage) == CopyUsage;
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
        if (buffers.HasTexture(context, name))
        {
            if (buffers.GetTextureSliceSize(context, name, 0) == size) return buffers.GetTexture(context, name);
            buffers.ClearContext(context);
        }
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

    private void DrawView(RenderSceneBuffersRD buffers, SceneTextures scene, WindowPlan windows, Rid lens,
        bool paint, Rid specular)
    {
        if (windows.Banded)
        {
            CopyFrame(scene, windows.Size);
            DrawBands(buffers, scene, windows, lens, specular);
            return;
        }

        var fullFrame = new PaintBand(0, windows.Size.Y);
        var coarse = new WindowTextures(scene.Source, scene.Depth);
        var fine = coarse;
        if (windows.Radius >= 0)
        {
            coarse = CoarseTarget.Get(buffers, windows.Size + Vector2I.One * windows.Radius, windows.KeepDepth);
            fine = windows.Brush.Enabled
                ? FineTarget.Get(buffers, windows.Size + Vector2I.One * windows.Brush.Radius, windows.KeepDepth) : coarse;
            ReduceTile(scene, coarse, fine, windows, fullFrame);
        }
        else if (paint) CopyFrame(scene, windows.Size);
        PaintBandPixels(windows.Size.X, fullFrame, PaintBindings(scene, coarse, fine, specular), lens);
    }

    private void CopyFrame(SceneTextures scene, Vector2I size)
    {
        var set = _gpu.Uniforms(UniformPass.Copy, _gpu.Copy.Shader, stackalloc Binding[]
            { Binding.Image(0, scene.Target), Binding.Image(1, scene.Source) });
        Dispatch(_gpu.Copy.Pipeline, set, Groups(size, Vector2I.One * LocalSize));
    }

    private void DrawBands(RenderSceneBuffersRD buffers, SceneTextures scene, WindowPlan windows, Rid lens, Rid specular)
    {
        int rows = BandRows(windows);
        var coarse = AllocateBand(buffers, windows, rows, windows.Radius, CoarseTarget, windows.Strips ? StripTarget : null);
        var fine = windows.Brush.Enabled
            ? AllocateBand(buffers, windows, rows, windows.Brush.Radius, FineTarget, windows.FineStrips ? FineStripTarget : null)
            : coarse;
        var uniforms = PaintBindings(scene, coarse.Moments, fine.Moments, specular);
        int coarseRow = 0, fineRow = 0;
        for (int start = 0; start < windows.Size.Y; start += rows)
        {
            var band = new PaintBand(start, Math.Min(start + rows, windows.Size.Y));
            if (windows.Strips)
            {
                ReduceBand(scene, windows, coarse, band, ref coarseRow);
                if (windows.FineStrips) ReduceBand(scene, windows, fine, band, ref fineRow);
                else if (windows.Brush.Enabled) ReduceTile(scene, fine.Moments, default, windows, band, fineOnly: true);
            }
            else ReduceTile(scene, coarse.Moments, fine.Moments, windows, band);
            int coarseOffset = windows.Strips ? band.Start % coarse.RingRows : 0;
            int fineOffset = windows.FineStrips ? band.Start % fine.RingRows : 0;
            PaintBandPixels(windows.Size.X, band, uniforms, lens, coarseOffset, fineOffset);
        }
    }

    private static int BandRows(WindowPlan windows)
    {
        long coarse = (windows.Size.X + windows.Radius) * (long)windows.TexelBytes * (windows.Strips ? 2 : 1);
        long fine = windows.Brush.Enabled
            ? (windows.Size.X + windows.Brush.Radius) * (long)windows.TexelBytes * (windows.FineStrips ? 2 : 1) : 0;
        // Each ring retains one radius of rows from the preceding dispatch.
        long halos = coarse * windows.Radius + fine * windows.Brush.Radius;
        int rows = (int)Math.Clamp((ScratchBudgetBytes - halos) / (coarse + fine), LocalSize, MaximumBandRows);
        return Math.Min(windows.Size.Y, rows / LocalSize * LocalSize);
    }

    private static BandScratch AllocateBand(RenderSceneBuffersRD buffers, WindowPlan windows, int rows,
        int radius, MomentTarget target, MomentTarget? strip)
    {
        int columns = windows.Size.X + radius;
        var moments = target.Get(buffers, new(columns, rows + radius), windows.KeepDepth);
        if (strip is not MomentTarget horizontal) return new(radius, moments, default, 0);
        int ringRows = rows + radius;
        return new(radius, moments, horizontal.Get(buffers, new(columns, ringRows), windows.KeepDepth), ringRows);
    }

    private void ReduceBand(SceneTextures scene, WindowPlan windows, BandScratch scratch, PaintBand band, ref int nextRow)
    {
        int radius = scratch.Radius;
        int columns = windows.Size.X + radius;
        int momentEnd = band.End + radius;
        int rowEnd = Math.Min(windows.Size.Y, momentEnd);
        // The horizontal and vertical rings let adjacent bands reuse the same halo without redoing its sums.
        if (nextRow < rowEnd)
        {
            Span<int> horizontal = stackalloc int[8] { windows.Size.X, radius, nextRow, scratch.RingRows, 0, 0, 0, 0 };
            _frame.AsSpan(^4).CopyTo(MemoryMarshal.Cast<int, float>(horizontal[4..]));
            RunStrip(WindowPass.Horizontal, new(scene.Source, scene.Depth), scratch.Ring,
                windows.KeepDepth, Groups(new(columns, rowEnd - nextRow), new(StripeLanes, 1)), horizontal);
        }

        bool wide = radius > VerticalTileRadiusLimit;
        int momentRows = momentEnd - nextRow;
        ReadOnlySpan<int> vertical = [windows.Size.Y, radius, nextRow, momentRows];
        RunStrip(wide ? WindowPass.WideVertical : WindowPass.Vertical, scratch.Ring, scratch.Moments,
            windows.KeepDepth, Groups(new(columns, momentRows), wide ? WideVerticalTile : VerticalTile), vertical);
        nextRow = momentEnd;
    }

    private void RunStrip(WindowPass pass, WindowTextures inputs, WindowTextures outputs, bool depth,
        Vector2I groups, ReadOnlySpan<int> constants)
    {
        var kernel = _gpu.PrepareMoments(BandedMoments, pass, depth);
        var uniformPass = pass == WindowPass.Horizontal ? UniformPass.StripHorizontal : UniformPass.StripVertical;
        ReadOnlySpan<Binding> bindings = stackalloc Binding[]
        {
            Binding.Sampled(0, _gpu.Nearest, inputs.Color), Binding.Image(2, outputs.Color),
            Binding.Sampled(1, _gpu.Nearest, inputs.Depth), Binding.Image(3, outputs.Depth),
        };
        var uniforms = _gpu.Uniforms(uniformPass, kernel.Shader, depth ? bindings : bindings[..2]);
        Dispatch(kernel.Pipeline, uniforms, groups, MemoryMarshal.AsBytes(constants));
    }

    private void ReduceTile(SceneTextures scene, WindowTextures boxes, WindowTextures fine, WindowPlan windows,
        PaintBand band, bool fineOnly = false)
    {
        bool paired = windows.Brush.Enabled && !fineOnly;
        bool banded = windows.Banded;
        var pass = (banded, paired) switch
        {
            (true, true) => WindowPass.BandPaired,
            (true, false) => WindowPass.BandTile,
            (false, true) => WindowPass.Paired,
            _ => WindowPass.Tile,
        };
        var shader = banded ? BandedMoments : !windows.KeepDepth ? ColorMoments : paired ? PairedMoments : TileMoments;
        var kernel = _gpu.PrepareMoments(shader, pass, windows.KeepDepth);
        var uniforms = TileBindings(kernel.Shader, pass, scene, boxes, fine, windows.KeepDepth);
        int radius = fineOnly ? windows.Brush.Radius : windows.Radius;
        var groups = Groups(new(windows.Size.X + radius, band.Rows + radius), MomentTile);
        Span<int> constants = stackalloc int[16];
        Dispatch(kernel.Pipeline, uniforms, groups,
            MemoryMarshal.AsBytes(TileConstants(constants, windows, band, radius, paired, banded)));
    }

    private ReadOnlySpan<int> TileConstants(Span<int> constants, WindowPlan windows, PaintBand band, int radius,
        bool paired, bool banded)
    {
        constants[0] = windows.Size.X;
        constants[1] = windows.Size.Y;
        constants[2] = radius;
        constants[3] = BitConverter.SingleToInt32Bits(windows.Brush.End);
        _frame.AsSpan(^4).CopyTo(MemoryMarshal.Cast<int, float>(constants[4..8]));
        int count = 8;
        if (paired)
        {
            constants[count++] = windows.Brush.Radius;
            constants[count++] = windows.KeepDepth ? 1 : 0;
            constants[count++] = 0;
            constants[count++] = 0;
        }
        if (banded)
        {
            constants[count++] = band.Start;
            constants[count++] = band.End;
            constants[count++] = 0;
            constants[count++] = 0;
        }
        return constants[..count];
    }

    private Rid TileBindings(Rid shader, WindowPass pass, SceneTextures scene, WindowTextures boxes, WindowTextures fine, bool keepDepth)
    {
        Span<Binding> bindings = stackalloc Binding[7];
        bool banded = pass is WindowPass.BandTile or WindowPass.BandPaired;
        bindings[0] = Binding.Image(0, banded ? scene.Source : scene.Target);
        bindings[1] = Binding.Sampled(1, _gpu.Nearest, scene.Depth);
        bindings[2] = Binding.Image(2, boxes.Color);
        int count = 3;
        if (!banded) bindings[count++] = Binding.Image(4, scene.Source);
        if (keepDepth) bindings[count++] = Binding.Image(3, boxes.Depth);
        if (pass is WindowPass.Paired or WindowPass.BandPaired)
        {
            bindings[count++] = Binding.Image(5, fine.Color);
            if (keepDepth) bindings[count++] = Binding.Image(6, fine.Depth);
        }
        var uniformPass = pass switch
        {
            WindowPass.Tile => UniformPass.Tile,
            WindowPass.Paired => UniformPass.Paired,
            WindowPass.BandTile => UniformPass.BandTile,
            WindowPass.BandPaired => UniformPass.BandPaired,
            _ => throw new ArgumentOutOfRangeException(nameof(pass)),
        };
        return _gpu.Uniforms(uniformPass, shader, bindings[..count]);
    }

    private void PaintBandPixels(int width, PaintBand band, Rid uniforms, Rid lens, int coarseOffset = 0, int fineOffset = 0)
    {
        Span<int> constants = stackalloc int[_frame.Length];
        _frame.AsSpan(..^4).CopyTo(MemoryMarshal.Cast<int, float>(constants[..^4]));
        constants[^4] = band.Start;
        constants[^3] = band.End;
        constants[^2] = coarseOffset;
        constants[^1] = fineOffset;
        Dispatch(_gpu.Main.Pipeline, uniforms, Groups(new(width, band.Rows), Vector2I.One * LocalSize),
            MemoryMarshal.AsBytes(constants), lens);
    }

    private static Vector2I Groups(Vector2I size, Vector2I tile) => (size + tile - Vector2I.One) / tile;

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
