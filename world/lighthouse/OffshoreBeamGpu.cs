using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class OffshoreBeamGpu
{
    private enum Inputs
    {
        LensFinish, Shaft, ShaftComposite, Highlight, Horizontal, Vertical,
        ShaftCamera, ShaftCompositeCamera, StarCamera,
    }
    private enum StarPass { FirstExposure = -2, Highlight = 0, Horizontal = 1, Vertical = 2 }
    private const int CameraFloats = 52;
    private const int BeamHullCorners = 8;
    private const int FarCapBit = 4;
    private const float EyePlaneW = 0.001f;
    private const float SubpixelPupilDiameter = 0.6f, ResolvedPupilDiameter = 1.7f;
    private const float SignalGlow = 0.65f, SignalFlash = 10f;
    private static readonly float FlashEdgeCosine = Mathf.Cos(Mathf.DegToRad(7f));
    private static readonly float FlashCoreCosine = Mathf.Cos(Mathf.DegToRad(1.5f));
    private static readonly StringName Context = "watcher_offshore_beam", Shaft = "shaft", StarB = "star_filter";
    private static readonly Vector2I StarTile = new(24, 24);
    private readonly System.Collections.Generic.List<StringName> _pupilImages = new();
    private readonly OilPaintGpu _gpu;
    private readonly Rid _view;
    private readonly OilPaintGpu.Kernel[] _trace = new OilPaintGpu.Kernel[2];
    private OilPaintGpu.Kernel _shaftComposite, _star;
    private readonly Rid _gobo, _noise;
    private readonly record struct Key(Rid Shader, Rid First, Rid Second, Rid Third);
    private readonly (Key Key, Rid Uniforms)[] _sets = new (Key, Rid)[Enum.GetValues<Inputs>().Length];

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
        bool drawShaft = region.HasArea();
        Rid shaft = drawShaft ? Target(buffers, Shaft, low, RenderingDevice.DataFormat.R16G16B16A16Sfloat) : default;
        Rid star = depth;
        var pupilImage = PupilImage(layer);
        if (beam.Active && values[35] <= 0 && buffers.HasTexture(Context, pupilImage)) {
            star = buffers.GetTexture(Context, pupilImage);
            values[35] = -1; // Only the dark-adaptation sample survives after alignment.
        }
        var bytes = MemoryMarshal.AsBytes(values);
        if (_gpu.Device.BufferUpdate(_view, 0, (uint)bytes.Length, bytes) != Error.Ok)
            throw new InvalidOperationException("Cannot upload the offshore beam camera.");
        // Sample the lamp before the shaft adds background radiance to the pupil.
        if (values[35] > 0f) star = Star(buffers, layer, depth, pupilImage);
        if (drawShaft) CompositeShaft(buffers, layer, depth, shaft, region.Size, beam.ResolutionDivisor);
        return Set(Inputs.LensFinish, _gpu.Main.Shader, star);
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
        CloudShaderSource.Copy(values[36..], new(0f, Time.GetTicksMsec() * 0.001f, Engine.GetFramesDrawn() & 15, beam.SeaLevel));
        float pupilPadding = PupilPadding(beam, projection, clip, height);
        Rect2I region = default;
        for (int face = 0; face < (int)beam.Lens.W; ++face) {
            var bounds = BeamBounds(beam, face, clip, low, pupilPadding);
            if (bounds.HasArea()) region = region.HasArea() ? region.Merge(bounds) : bounds;
        }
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
        var inputs = Set(Inputs.ShaftComposite, _shaftComposite.Shader, depth, shaft, color);
        Run(_shaftComposite, inputs, size * divisor, Inputs.ShaftCompositeCamera);
    }

    private void Trace(RenderSceneBuffersRD buffers, uint layer, Rid shaft, Vector2I size)
    {
        bool msaa = buffers.GetMsaa3D() != RenderingServer.ViewportMsaa.Disabled;
        ref var kernel = ref _trace[msaa ? 1 : 0];
        if (!kernel.Pipeline.IsValid) kernel = LoadKernel(msaa ? "offshore_trace_msaa" : "offshore_trace");
        var depth = buffers.GetDepthLayer(layer, msaa);
        // NoiseTexture2D can replace its rendering texture when generation finishes.
        Rid mist = RenderingServer.TextureGetRdTexture(MistResource.GetRid());
        Run(kernel, Set(Inputs.Shaft, kernel.Shader, depth, shaft, mist), size, Inputs.ShaftCamera);
    }

    private Rid Star(RenderSceneBuffersRD buffers, uint layer, Rid depth, StringName pupilImage)
    {
        if (!_star.Pipeline.IsValid) _star = LoadKernel("offshore_star");
        bool fresh = !buffers.HasTexture(Context, pupilImage);
        var first = Target(buffers, pupilImage, StarTile, RenderingDevice.DataFormat.R32G32Sfloat);
        var second = Target(buffers, StarB, StarTile, RenderingDevice.DataFormat.R32G32Sfloat);
        var source = Set(Inputs.Highlight, _star.Shader, buffers.GetColorLayer(layer, false), depth, first);
        Run(_star, source, StarTile, Inputs.StarCamera, fresh ? StarPass.FirstExposure : StarPass.Highlight);
        Run(_star, Set(Inputs.Horizontal, _star.Shader, first, depth, second), StarTile, Inputs.StarCamera, StarPass.Horizontal);
        Run(_star, Set(Inputs.Vertical, _star.Shader, second, depth, first), StarTile, Inputs.StarCamera, StarPass.Vertical);
        return first;
    }

    private OilPaintGpu.Kernel LoadKernel(string name)
    {
        var kernel = _gpu.Compile(GD.Load<RDShaderFile>($"res://world/lighthouse/{name}.glsl"));
        return kernel.Pipeline.IsValid ? kernel : throw new InvalidOperationException($"Cannot compile {name}.");
    }

    private static Vector2I Divide(Vector2I size, int stride) => (size + Vector2I.One * (stride-1)) / stride;

    private static Rid Target(RenderSceneBuffersRD buffers, StringName name, Vector2I size, RenderingDevice.DataFormat format)
    {
        if (buffers.HasTexture(Context, name))
        {
            if (buffers.GetTextureSliceSize(Context, name, 0) == size) return buffers.GetTexture(Context, name);
            buffers.ClearContext(Context);
        }
        var texture = buffers.CreateTexture(Context, name, format, (uint)OilPaintEffect.CopyUsage,
            RenderingDevice.TextureSamples.Samples1, size, 1, 1, false, false);
        return texture.IsValid ? texture : throw new InvalidOperationException($"Cannot allocate {name}.");
    }

    private Rid Set(Inputs slot, Rid shader, Rid first = default, Rid second = default, Rid third = default)
    {
        var key = new Key(shader, first, second, third);
        ref var entry = ref _sets[(int)slot];
        if (key == entry.Key && _gpu.Device.UniformSetIsValid(entry.Uniforms)) return entry.Uniforms;
        Godot.Collections.Array<RDUniform> bindings = [];
        bool camera = slot is Inputs.LensFinish or Inputs.ShaftCamera or Inputs.ShaftCompositeCamera or Inputs.StarCamera;
        if (camera) bindings.Add(Uniform(0, RenderingDevice.UniformType.UniformBuffer, _view));
        if (slot == Inputs.LensFinish) bindings.Add(Sample(1, first, true));
        if (slot == Inputs.Shaft) {
            bindings.Add(Sample(0, first));
            bindings.Add(Uniform(1, RenderingDevice.UniformType.Image, second));
            bindings.Add(Uniform(2, RenderingDevice.UniformType.SamplerWithTexture, _gpu.Repeat, _gobo));
            bindings.Add(Sample(3, _noise));
            bindings.Add(Uniform(4, RenderingDevice.UniformType.SamplerWithTexture, _gpu.Repeat, third));
        }
        if (slot is Inputs.ShaftComposite or Inputs.Highlight or Inputs.Horizontal or Inputs.Vertical) {
            bindings.Add(Sample(0, first));
            bindings.Add(Sample(1, second));
            bindings.Add(Uniform(2, RenderingDevice.UniformType.Image, third));
        }
        var set = UniformSetCacheRD.GetCache(shader, camera ? 1u : 0u, bindings);
        if (!set.IsValid) throw new InvalidOperationException("Invalid offshore shader bindings.");
        entry = (key, set);
        return set;
    }

    private RDUniform Sample(int binding, Rid image, bool linear = false) =>
        Uniform(binding, RenderingDevice.UniformType.SamplerWithTexture, linear ? _gpu.Linear : _gpu.Nearest, image);

    private static RDUniform Uniform(int binding, RenderingDevice.UniformType type, params Rid[] ids)
    {
        var uniform = new RDUniform { Binding = binding, UniformType = type };
        foreach (var id in ids) uniform.AddId(id);
        return uniform;
    }

    private void Run(OilPaintGpu.Kernel kernel, Rid inputs, Vector2I size, Inputs camera, StarPass? stage = null)
    {
        var device = _gpu.Device;
        var group = Divide(size, 8);
        long list = device.ComputeListBegin();
        device.ComputeListBindComputePipeline(list, kernel.Pipeline);
        device.ComputeListBindUniformSet(list, inputs, 0);
        device.ComputeListBindUniformSet(list, Set(camera, kernel.Shader), 1);
        if (stage is StarPass pass) {
            ReadOnlySpan<int> push = [(int)pass];
            device.ComputeListSetPushConstant(list, MemoryMarshal.AsBytes(push), 4);
        }
        device.ComputeListDispatch(list, (uint)group.X, (uint)group.Y, 1);
        device.ComputeListEnd();
    }
}
