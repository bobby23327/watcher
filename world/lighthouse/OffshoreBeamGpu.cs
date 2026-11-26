using Godot;
using System;
using System.Runtime.InteropServices;

internal sealed class OffshoreBeamGpu
{
    private enum Inputs { Composite, Shaft, Highlight, Horizontal, Vertical, ShaftCamera, StarCamera }
    private enum StarPass { FirstExposure = -2, Highlight = 0, Horizontal = 1, Vertical = 2 }
    private const int CameraFloats = 48;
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
    private OilPaintGpu.Kernel _star;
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

    internal Rid Prepare(RenderSceneBuffersRD buffers, RenderSceneData scene, uint layer, OffshoreBeam beam, float wind)
    {
        Rid depth = buffers.GetDepthLayer(layer, false);
        Span<float> values = stackalloc float[CameraFloats];
        var size = buffers.GetInternalSize();
        var low = beam.Active ? Divide(size, beam.ResolutionDivisor) : Vector2I.One;
        var region = WriteView(values, scene, layer, beam, wind, low, size.Y);
        Rid shaft = depth, star = depth;
        if (beam.Active && region.HasArea())
            shaft = Target(buffers, Shaft, low, RenderingDevice.DataFormat.R16G16Sfloat);
        var pupilImage = PupilImage(layer);
        if (beam.Active && values[35] <= 0 && buffers.HasTexture(Context, pupilImage)) {
            star = buffers.GetTexture(Context, pupilImage);
            values[35] = -1; // Only the dark-adaptation sample survives after alignment.
        }
        var bytes = MemoryMarshal.AsBytes(values);
        if (_gpu.Device.BufferUpdate(_view, 0, (uint)bytes.Length, bytes) != Error.Ok)
            throw new InvalidOperationException("Cannot upload the offshore beam camera.");
        if (beam.Active)
        {
            if (region.HasArea()) Trace(buffers, layer, shaft, region.Size);
            if (values[35] > 0f) star = Star(buffers, layer, depth, pupilImage);
        }
        return Set(Inputs.Composite, _gpu.Main.Shader, shaft, star);
    }

    private StringName PupilImage(uint view)
    {
        while (_pupilImages.Count <= view) _pupilImages.Add(new StringName($"pupil_{_pupilImages.Count}"));
        return _pupilImages[(int)view];
    }

    private static Rect2I WriteView(Span<float> values, RenderSceneData scene, uint layer, OffshoreBeam beam, float wind,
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
        CloudShaderSource.Copy(values[36..], new(wind, Time.GetTicksMsec() * 0.001f, Engine.GetFramesDrawn() & 15, beam.SeaLevel));
        Rect2I region = default;
        for (int face = 0; face < (int)beam.Lens.W; ++face) {
            var bounds = BeamBounds(beam, face, clip, low);
            if (bounds.HasArea()) region = region.HasArea() ? region.Merge(bounds) : bounds;
        }
        CloudShaderSource.Copy(values[40..], new(region.Position.X, region.Position.Y, region.End.X, region.End.Y));
        CloudShaderSource.Copy(values[44..], ProjectSignal(beam, pose, projection, clip, height));
        return region;
    }

    private static Rect2I BeamBounds(OffshoreBeam beam, int face, Projection clip, Vector2I size)
    {
        // Enclose both circular caps. Crossing the eye plane requires a conservative full-screen dispatch.
        var axis = beam.FaceDirection(face);
        var right = axis.Cross(Vector3.Up).Normalized();
        var up = right.Cross(axis);
        Vector2 lo = Vector2.One, hi = Vector2.Zero;
        int visible = 0;
        for (int i = 0; i < 8; ++i) {
            float run = i < 4 ? OffshoreBeam.StartMeters : OffshoreBeam.ReachMeters;
            var corner = right * ((i & 1) == 0 ? -1f : 1f) + up * ((i & 2) == 0 ? -1f : 1f);
            var point = beam.Position + run * axis + (OffshoreBeam.PupilRadiusMeters + OffshoreBeam.HaloSlope * run) * corner;
            var p = clip * new Vector4(point.X, point.Y, point.Z, 1);
            if (p.W <= 0.001f) continue;
            visible++;
            var uv = new Vector2(p.X, p.Y) * (0.5f / p.W) + Vector2.One * 0.5f;
            lo = lo.Min(uv); hi = hi.Max(uv);
        }
        if (visible == 0) return default;
        if (visible < 8) return new(Vector2I.Zero,size);
        var start = ((Vector2I)(lo * size).Floor() - Vector2I.One).Clamp(Vector2I.Zero,size);
        var end = ((Vector2I)(hi * size).Ceil() + Vector2I.One).Clamp(Vector2I.Zero,size);
        return new(start, end-start);
    }

    private static Vector4 ProjectPupil(OffshoreBeam beam, Vector3 eye, Projection clip)
    {
        if (!beam.Active || !TryProject(clip, beam.Position, out var screen)) return default;
        float alignment = FaceAlignment(beam, (eye - beam.Position).Normalized());
        return new(screen.X, screen.Y, screen.Z, Mathf.SmoothStep(0.978f, 0.998f, alignment));
    }

    private static Vector4 ProjectSignal(OffshoreBeam beam, Transform3D pose, Projection projection, Projection clip, int height)
    {
        if (!beam.Active || !TryProject(clip, beam.LanternCenter, out var screen)) return default;
        float diameter = Mathf.Abs(projection.Y.Y) * OffshoreBeam.PupilRadiusMeters * height / screen.W;
        float unresolved = 1f - Mathf.SmoothStep(SubpixelPupilDiameter, ResolvedPupilDiameter, diameter);
        if (unresolved <= 0f) return default;

        var toEye = projection.W.W > 0.5f ? pose.Basis.Z : (pose.Origin - beam.LanternCenter).Normalized();
        // At this scale the room's own frame can cover the same texel as its lamp.
        var front = ClipPoint(clip, beam.LanternCenter + toEye * beam.LanternRadius);
        float depth = front.W > 0f ? Mathf.Min(1f, front.Z / front.W) : 1f;
        float flash = Mathf.SmoothStep(FlashEdgeCosine, FlashCoreCosine, FaceAlignment(beam, toEye));
        return new(screen.X, screen.Y, depth, unresolved * (SignalGlow + SignalFlash * flash));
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

    private void Trace(RenderSceneBuffersRD buffers, uint layer, Rid shaft, Vector2I size)
    {
        bool msaa = buffers.GetMsaa3D() != RenderingServer.ViewportMsaa.Disabled;
        ref var kernel = ref _trace[msaa ? 1 : 0];
        if (!kernel.Pipeline.IsValid) kernel = LoadKernel(msaa ? "offshore_trace_msaa" : "offshore_trace");
        var depth = buffers.GetDepthLayer(layer, msaa);
        Run(kernel, Set(Inputs.Shaft, kernel.Shader, depth, shaft), size);
    }

    private Rid Star(RenderSceneBuffersRD buffers, uint layer, Rid depth, StringName pupilImage)
    {
        if (!_star.Pipeline.IsValid) _star = LoadKernel("offshore_star");
        bool fresh = !buffers.HasTexture(Context, pupilImage);
        var first = Target(buffers, pupilImage, StarTile, RenderingDevice.DataFormat.R32G32Sfloat);
        var second = Target(buffers, StarB, StarTile, RenderingDevice.DataFormat.R32G32Sfloat);
        var source = Set(Inputs.Highlight, _star.Shader, buffers.GetColorLayer(layer, false), depth, first);
        Run(_star, source, StarTile, fresh ? StarPass.FirstExposure : StarPass.Highlight);
        Run(_star, Set(Inputs.Horizontal, _star.Shader, first, depth, second), StarTile, StarPass.Horizontal);
        Run(_star, Set(Inputs.Vertical, _star.Shader, second, depth, first), StarTile, StarPass.Vertical);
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
        bool camera = slot is Inputs.Composite or Inputs.ShaftCamera or Inputs.StarCamera;
        if (camera) bindings.Add(Uniform(0, RenderingDevice.UniformType.UniformBuffer, _view));
        if (slot == Inputs.Composite) {
            bindings.Add(Sample(1, first));
            bindings.Add(Sample(2, second, true));
        }
        if (slot == Inputs.Shaft) {
            bindings.Add(Sample(0, first));
            bindings.Add(Uniform(1, RenderingDevice.UniformType.Image, second));
            bindings.Add(Uniform(2, RenderingDevice.UniformType.SamplerWithTexture, _gpu.Repeat, _gobo));
            bindings.Add(Sample(3, _noise));
        }
        if (slot is Inputs.Highlight or Inputs.Horizontal or Inputs.Vertical) {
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

    private void Run(OilPaintGpu.Kernel kernel, Rid inputs, Vector2I size, StarPass? stage = null)
    {
        var device = _gpu.Device;
        var group = Divide(size, 8);
        long list = device.ComputeListBegin();
        device.ComputeListBindComputePipeline(list, kernel.Pipeline);
        device.ComputeListBindUniformSet(list, inputs, 0);
        device.ComputeListBindUniformSet(list, Set(stage.HasValue ? Inputs.StarCamera : Inputs.ShaftCamera, kernel.Shader), 1);
        if (stage is StarPass pass) {
            ReadOnlySpan<int> push = [(int)pass];
            device.ComputeListSetPushConstant(list, MemoryMarshal.AsBytes(push), 4);
        }
        device.ComputeListDispatch(list, (uint)group.X, (uint)group.Y, 1);
        device.ComputeListEnd();
    }
}
