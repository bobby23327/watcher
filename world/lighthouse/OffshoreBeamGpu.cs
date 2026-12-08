using Godot;
using System;
using System.Runtime.InteropServices;
using Binding = OilPaintGpu.Binding;
using UniformPass = OilPaintGpu.UniformPass;

internal sealed class OffshoreBeamGpu
{
    private enum StarPass { FirstExposure = -2, Highlight = 0, Horizontal = 1, Vertical = 2 }
    private const int CameraFloats = 52;
    private const int PupilWeightSlot = 35;
    private const int ExposureTimeSlot = 37;
    private const int BeamHullCorners = 8;
    private const int FarCapBit = 4;
    private const int ShaftAllocationStep = 64;
    private const int RetainedShaftAreaRatio = 2;
    private const float EyePlaneW = 0.001f;
    private const float SubpixelPupilDiameter = 0.6f, ResolvedPupilDiameter = 1.7f;
    private const float SignalGlow = 0.65f, SignalFlash = 10f;
    private static readonly float FlashEdgeCosine = Mathf.Cos(Mathf.DegToRad(7f));
    private static readonly float FlashCoreCosine = Mathf.Cos(Mathf.DegToRad(1.5f));
    private static readonly StringName LensContext = "watcher_offshore_beam", ShaftContext = "watcher_offshore_shaft";
    private static readonly StringName Shaft = "shaft", StarB = "star_filter";
    private static readonly Vector2I StarTile = new(24, 24);
    private readonly System.Collections.Generic.List<StringName> _pupilImages = new();
    private readonly OilPaintGpu _gpu;
    private readonly Rid _view;
    private readonly OilPaintGpu.Kernel[] _trace = new OilPaintGpu.Kernel[2];
    private OilPaintGpu.Kernel _shaftComposite, _star;
    private readonly Rid _gobo, _noise;
    private readonly byte[] _uploadedView = new byte[CameraFloats * sizeof(float)];
    private bool _hasUploadedView;

    internal OffshoreBeamGpu(OilPaintGpu gpu)
    {
        _gpu = gpu;
        _view = gpu.Own(gpu.Device.UniformBufferCreate(CameraFloats * sizeof(float)));
        if (!_view.IsValid) throw new InvalidOperationException("Cannot allocate the offshore beam view buffer.");
        _gobo = RenderingServer.TextureGetRdTexture(GoboResource.GetRid());
        _noise = RenderingServer.TextureGetRdTexture(NoiseResource.GetRid());
    }

    // The texture's high-level resource owns its rendering texture.
    private static readonly Texture2D GoboResource = GD.Load<Texture2D>("res://world/lighthouse/prism_gobo.png");
    private static readonly Texture2D NoiseResource = GD.Load<Texture2D>("res://world/lighthouse/beam_jitter.png");
    private static readonly Texture2D MistResource = GD.Load<Texture2D>("res://world/weather/marine_noise.tres");

    internal Rid PrepareView(RenderSceneBuffersRD buffers, RenderSceneData scene, uint layer, OffshoreBeam beam)
    {
        Rid depth = buffers.GetDepthLayer(layer, false);
        Span<float> values = stackalloc float[CameraFloats];
        var size = buffers.GetInternalSize();
        var low = beam.Active ? Divide(size, beam.ResolutionDivisor) : Vector2I.One;
        var region = WriteView(values, scene, layer, beam, low, size.Y);
        Rid star = depth;
        var pupilImage = beam.Active ? PupilImage(layer) : null;
        if (beam.Active && values[PupilWeightSlot] <= 0f && buffers.HasTexture(LensContext, pupilImage))
        {
            star = buffers.GetTexture(LensContext, pupilImage);
            values[PupilWeightSlot] = -1f; // Only the dark-adaptation sample survives after alignment.
        }
        // The clock is only consumed by a new exposure or a pupil with history.
        if (values[PupilWeightSlot] != 0f) values[ExposureTimeSlot] = Time.GetTicksMsec() * 0.001f;
        UploadView(MemoryMarshal.AsBytes(values));
        // Sample the lamp before the shaft adds background radiance to the pupil.
        if (values[PupilWeightSlot] > 0f) star = Star(buffers, layer, depth, pupilImage);
        if (region.HasArea())
        {
            var shaft = ShaftTarget(buffers, low, region.Size);
            CompositeShaft(buffers, layer, depth, shaft, region.Size, beam.ResolutionDivisor);
        }
        return _gpu.Uniforms(UniformPass.LensFinish, _gpu.Main.Shader,
            stackalloc Binding[] { Binding.Buffer(0, _view), Binding.Sampled(1, _gpu.Linear, star) }, index: 1);
    }

    internal static void ClearShaft(RenderSceneBuffersRD buffers)
    {
        if (buffers.HasTexture(ShaftContext, Shaft)) buffers.ClearContext(ShaftContext);
    }

    private void UploadView(ReadOnlySpan<byte> bytes)
    {
        if (_hasUploadedView && bytes.SequenceEqual(_uploadedView)) return;
        if (_gpu.Device.BufferUpdate(_view, 0, (uint)bytes.Length, bytes) != Error.Ok)
            throw new InvalidOperationException("Cannot upload the offshore beam camera.");
        bytes.CopyTo(_uploadedView);
        _hasUploadedView = true;
    }

    private StringName PupilImage(uint view)
    {
        while (_pupilImages.Count <= view) _pupilImages.Add(new StringName($"pupil_{_pupilImages.Count}"));
        return _pupilImages[(int)view];
    }

    private static Rect2I WriteView(Span<float> values, RenderSceneData scene, uint layer, OffshoreBeam beam,
        Vector2I low, int height)
    {
        var pose = scene.GetCamTransform().TranslatedLocal(scene.GetViewEyeOffset(layer));
        var projection = scene.GetViewProjection(layer);
        var clip = projection * new Projection(pose.AffineInverse());
        var inverse = clip.Inverse();
        for (int i = 0; i < 4; ++i) CloudShaderSource.Copy(values[(i*4)..], inverse[i]);
        Vector3 eye = pose.Origin;
        CloudShaderSource.Copy(values[16..], new(eye.X, eye.Y, eye.Z, projection.W.W));
        CloudShaderSource.Copy(values[20..], beam.Lens);
        CloudShaderSource.Copy(values[24..], beam.Axis);
        CloudShaderSource.Copy(values[28..], beam.Radiance);
        var pupil = ProjectPupil(beam, eye, clip);
        CloudShaderSource.Copy(values[32..], pupil);
        float pupilPadding = PupilPadding(beam, projection, clip, height);
        Rect2I region = default;
        for (int face = 0; face < (int)beam.Lens.W; ++face) {
            var bounds = BeamBounds(beam, face, clip, low, pupilPadding);
            if (bounds.HasArea()) region = region.HasArea() ? region.Merge(bounds) : bounds;
        }
        CloudShaderSource.Copy(values[36..], new(0f, 0f, region.HasArea() ? Engine.GetFramesDrawn() & 15 : 0, beam.SeaLevel));
        CloudShaderSource.Copy(values[40..], new(region.Position.X, region.Position.Y, region.End.X, region.End.Y));
        CloudShaderSource.Copy(values[44..], ProjectSignal(beam, pose, projection, clip, height));
        CloudShaderSource.Copy(values[48..], new(beam.TraceStartMeters, pupilPadding, beam.RainDrift.X, beam.RainDrift.Y));
        return region;
    }

    private static float PupilPadding(OffshoreBeam beam, Projection projection, Projection clip, int height)
    {
        if (!beam.Active || beam.HasLanternGeometry) return 0f;
        // The launch can fall between two low-resolution rays even when the signal is visible.
        float depth = Mathf.Max(0f, ClipPoint(clip, beam.Position).W);
        float texelRadius = Mathf.Sqrt(2f) * depth * beam.ResolutionDivisor / (Mathf.Abs(projection.Y.Y) * height);
        return Mathf.Max(0f, texelRadius - OffshoreBeam.PupilRadiusMeters);
    }

    private static Rect2I BeamBounds(OffshoreBeam beam, int face, Projection clip, Vector2I size, float pupilPadding)
    {
        var axis = beam.FaceDirection(face);
        var right = axis.Cross(Vector3.Up).Normalized();
        var up = right.Cross(axis);
        Span<Vector4> corners = stackalloc Vector4[BeamHullCorners];
        for (int i = 0; i < corners.Length; ++i)
        {
            float run = (i & FarCapBit) == 0 ? beam.TraceStartMeters : OffshoreBeam.ReachMeters;
            var corner = right * ((i & 1) == 0 ? -1f : 1f) + up * ((i & 2) == 0 ? -1f : 1f);
            float radius = OffshoreBeam.PupilRadiusMeters + OffshoreBeam.HaloSlope * run + pupilPadding;
            var point = beam.Position + run * axis + radius * corner;
            corners[i] = ClipPoint(clip, point);
        }
        return ProjectHullBounds(corners, size);
    }

    internal static Rect2I ProjectHullBounds(ReadOnlySpan<Vector4> corners, Vector2I size)
    {
        if (corners.Length != BeamHullCorners) throw new ArgumentException("Expected two four-corner beam caps.", nameof(corners));
        if (size.X <= 0 || size.Y <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        var lo = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var hi = -lo;
        for (int i = 0; i < corners.Length; ++i)
        {
            var point = corners[i];
            if (point.W <= EyePlaneW) continue;
            ExpandBounds(new(point.X, point.Y), point.W, ref lo, ref hi);
            // The clipped convex hull bounds the beam even when its cap crosses behind the eye.
            for (int edge = 1; edge <= FarCapBit; edge <<= 1)
            {
                var neighbor = corners[i ^ edge];
                if (neighbor.W > EyePlaneW) continue;
                ExpandBounds(IntersectEyePlane(point, neighbor), EyePlaneW, ref lo, ref hi);
            }
        }
        var pixel = Vector2.One / size;
        if (lo.X > 1f + pixel.X || lo.Y > 1f + pixel.Y || hi.X < -pixel.X || hi.Y < -pixel.Y) return default;
        var start = (Vector2I)(lo.Clamp(Vector2.Zero, Vector2.One) * size).Floor() - Vector2I.One;
        var end = (Vector2I)(hi.Clamp(Vector2.Zero, Vector2.One) * size).Ceil() + Vector2I.One;
        start = start.Max(Vector2I.Zero);
        return new(start, end.Min(size) - start);
    }

    private static Vector2 IntersectEyePlane(Vector4 point, Vector4 neighbor)
    {
        // A crossing against the eye plane magnifies cancellation from kilometre-scale endpoints.
        double t = (point.W - (double)EyePlaneW) / (point.W - (double)neighbor.W);
        return new((float)(point.X + (neighbor.X - (double)point.X) * t),
            (float)(point.Y + (neighbor.Y - (double)point.Y) * t));
    }

    private static void ExpandBounds(Vector2 point, float w, ref Vector2 lo, ref Vector2 hi)
    {
        var uv = point * (0.5f / w) + Vector2.One * 0.5f;
        lo = lo.Min(uv);
        hi = hi.Max(uv);
    }

    private static Vector4 ProjectPupil(OffshoreBeam beam, Vector3 eye, Projection clip)
    {
        if (!beam.Active || !TryProject(clip, beam.Position, out var screen)) return default;
        float alignment = FaceAlignment(beam, (eye - beam.Position).Normalized());
        return new(screen.X, screen.Y, screen.Z, Mathf.SmoothStep(0.978f, 0.998f, alignment));
    }

    private static Vector4 ProjectSignal(OffshoreBeam beam, Transform3D pose, Projection projection, Projection clip, int height)
    {
        if (!beam.Active || !TryProject(clip, beam.Position, out var screen)) return default;
        float diameter = Mathf.Abs(projection.Y.Y) * OffshoreBeam.PupilRadiusMeters * height / screen.W;
        float signalWeight = beam.HasLanternGeometry
            ? 1f - Mathf.SmoothStep(SubpixelPupilDiameter, ResolvedPupilDiameter, diameter) : 1f;
        if (signalWeight <= 0f) return default;

        var toEye = projection.W.W > 0.5f ? pose.Basis.Z : (pose.Origin - beam.LanternCenter).Normalized();
        // At this scale the room's own frame can cover the same texel as its lamp.
        var front = ClipPoint(clip, beam.LanternCenter + toEye * beam.LanternRadius);
        float depth = front.W > 0f ? Mathf.Min(1f, front.Z / front.W) : 1f;
        float flash = Mathf.SmoothStep(FlashEdgeCosine, FlashCoreCosine, FaceAlignment(beam, toEye));
        return new(screen.X, screen.Y, depth, signalWeight * (SignalGlow + SignalFlash * flash));
    }

    private static bool TryProject(Projection clip, Vector3 position, out Vector4 screen)
    {
        var projected = ClipPoint(clip, position);
        screen = default;
        if (projected.W <= 0 || projected.Z < 0 || projected.Z > projected.W) return false;
        var uv = new Vector2(projected.X, projected.Y) * (0.5f / projected.W) + Vector2.One * 0.5f;
        screen = new(uv.X, uv.Y, projected.Z / projected.W, projected.W);
        return uv.X > 0 && uv.X < 1 && uv.Y > 0 && uv.Y < 1;
    }

    private static Vector4 ClipPoint(Projection clip, Vector3 point) => clip * new Vector4(point.X, point.Y, point.Z, 1f);

    private static float FaceAlignment(OffshoreBeam beam, Vector3 direction)
    {
        float alignment = -1f;
        for (int i = 0; i < (int)beam.Lens.W; ++i)
            alignment = Mathf.Max(alignment, direction.Dot(beam.FaceDirection(i)));
        return alignment;
    }

    private void CompositeShaft(RenderSceneBuffersRD buffers, uint layer, Rid depth, Rid shaft, Vector2I size, int divisor)
    {
        Trace(buffers, layer, shaft, size);
        if (!_shaftComposite.Pipeline.IsValid) _shaftComposite = LoadKernel("offshore_composite");
        var color = buffers.GetColorLayer(layer, false);
        var inputs = FilterSet(UniformPass.ShaftComposite, _shaftComposite.Shader, depth, shaft, color);
        Run(_shaftComposite, inputs, size * divisor, UniformPass.ShaftCompositeCamera);
    }

    private void Trace(RenderSceneBuffersRD buffers, uint layer, Rid shaft, Vector2I size)
    {
        bool msaa = buffers.GetMsaa3D() != RenderingServer.ViewportMsaa.Disabled;
        ref var kernel = ref _trace[msaa ? 1 : 0];
        if (!kernel.Pipeline.IsValid) kernel = LoadKernel(msaa ? "offshore_trace_msaa" : "offshore_trace");
        var depth = buffers.GetDepthLayer(layer, msaa);
        // NoiseTexture2D can replace its rendering texture when generation finishes.
        Rid mist = RenderingServer.TextureGetRdTexture(MistResource.GetRid());
        var inputs = _gpu.Uniforms(UniformPass.Shaft, kernel.Shader, stackalloc Binding[]
        {
            Binding.Sampled(0, _gpu.Nearest, depth), Binding.Image(1, shaft),
            Binding.Sampled(2, _gpu.Repeat, _gobo), Binding.Sampled(3, _gpu.Nearest, _noise),
            Binding.Sampled(4, _gpu.Repeat, mist),
        });
        Run(kernel, inputs, size, UniformPass.ShaftCamera);
    }

    private Rid Star(RenderSceneBuffersRD buffers, uint layer, Rid depth, StringName pupilImage)
    {
        if (!_star.Pipeline.IsValid) _star = LoadKernel("offshore_star");
        bool fresh = !buffers.HasTexture(LensContext, pupilImage);
        var first = Target(buffers, LensContext, pupilImage, StarTile, RenderingDevice.DataFormat.R32G32Sfloat);
        var second = Target(buffers, LensContext, StarB, StarTile, RenderingDevice.DataFormat.R32G32Sfloat);
        var source = FilterSet(UniformPass.Highlight, _star.Shader, buffers.GetColorLayer(layer, false), depth, first);
        Run(_star, source, StarTile, UniformPass.StarCamera, fresh ? StarPass.FirstExposure : StarPass.Highlight);
        Run(_star, FilterSet(UniformPass.StarHorizontal, _star.Shader, first, depth, second),
            StarTile, UniformPass.StarCamera, StarPass.Horizontal);
        Run(_star, FilterSet(UniformPass.StarVertical, _star.Shader, second, depth, first),
            StarTile, UniformPass.StarCamera, StarPass.Vertical);
        return first;
    }

    private OilPaintGpu.Kernel LoadKernel(string name)
    {
        var kernel = _gpu.Compile(GD.Load<RDShaderFile>($"res://world/lighthouse/{name}.glsl"));
        return kernel.Pipeline.IsValid ? kernel : throw new InvalidOperationException($"Cannot compile {name}.");
    }

    private static Vector2I Divide(Vector2I size, int stride) => (size + Vector2I.One * (stride-1)) / stride;

    private static Rid ShaftTarget(RenderSceneBuffersRD buffers, Vector2I full, Vector2I region)
    {
        // A moving beam can cross the next texel every frame. Retain a small capacity margin for its next bounds.
        var extent = (Divide(region, ShaftAllocationStep) * ShaftAllocationStep).Min(full);
        if (buffers.HasTexture(ShaftContext, Shaft))
        {
            var current = buffers.GetTextureSliceSize(ShaftContext, Shaft, 0);
            if (buffers.GetViewCount() > 1) extent = extent.Max(current).Min(full);
            bool fits = current.X >= extent.X && current.Y >= extent.Y;
            bool close = current.X * (long)current.Y <= RetainedShaftAreaRatio * (long)extent.X * extent.Y;
            if (fits && close) return buffers.GetTexture(ShaftContext, Shaft);
        }
        return Target(buffers, ShaftContext, Shaft, extent, RenderingDevice.DataFormat.R16G16B16A16Sfloat);
    }

    private static Rid Target(RenderSceneBuffersRD buffers, StringName context, StringName name, Vector2I size,
        RenderingDevice.DataFormat format)
    {
        if (buffers.HasTexture(context, name))
        {
            if (buffers.GetTextureSliceSize(context, name, 0) == size) return buffers.GetTexture(context, name);
            buffers.ClearContext(context);
        }
        var texture = buffers.CreateTexture(context, name, format, (uint)OilPaintEffect.CopyUsage,
            RenderingDevice.TextureSamples.Samples1, size, 1, 1, false, false);
        return texture.IsValid ? texture : throw new InvalidOperationException($"Cannot allocate {name}.");
    }

    private Rid FilterSet(UniformPass pass, Rid shader, Rid first, Rid second, Rid output) =>
        _gpu.Uniforms(pass, shader, stackalloc Binding[]
            { Binding.Sampled(0, _gpu.Nearest, first), Binding.Sampled(1, _gpu.Nearest, second), Binding.Image(2, output) });

    private void Run(OilPaintGpu.Kernel kernel, Rid inputs, Vector2I size, UniformPass camera, StarPass? stage = null)
    {
        var view = _gpu.Uniforms(camera, kernel.Shader, stackalloc Binding[] { Binding.Buffer(0, _view) }, index: 1);
        var device = _gpu.Device;
        var group = Divide(size, 8);
        long list = device.ComputeListBegin();
        device.ComputeListBindComputePipeline(list, kernel.Pipeline);
        device.ComputeListBindUniformSet(list, inputs, 0);
        device.ComputeListBindUniformSet(list, view, 1);
        if (stage is StarPass pass) {
            ReadOnlySpan<int> push = [(int)pass];
            device.ComputeListSetPushConstant(list, MemoryMarshal.AsBytes(push), 4);
        }
        device.ComputeListDispatch(list, (uint)group.X, (uint)group.Y, 1);
        device.ComputeListEnd();
    }
}
