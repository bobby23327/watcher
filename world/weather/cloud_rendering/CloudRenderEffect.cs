using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class CloudRenderEffect : CompositorEffect
{
    public enum JitterMode
    {
        InterleavedGradient,
        SpatiotemporalBlueNoise,
    }

    private const int CameraFloats = 80;
    private const uint KeepHistoryFrames = 120;
    private const float CutDistanceSquared = 80f * 80f;
    private const float KilometersPerMeter = 0.001f;
    private readonly CloudShaderSource _source = new();
    private readonly Dictionary<Rid, ViewHistory> _history = new();
    private readonly CloudRenderGpu[] _gpu = new CloudRenderGpu[2];
    private readonly object _frameLock = new();
    private readonly HashSet<Rid> _reflections = new();
    private Frame _frame;
    private int _revision;
    private uint _lastSweep;
    private JitterMode _jitterSampling;

    private sealed record Frame(Rid Environment, float Background, float[] Values, Rid[] Textures, Motion Weather, OffshoreBeam Beam);
    private readonly record struct ViewHistory(uint GlobalFrame, int Sequence, Motion Weather, Transform3D Eye,
        Projection Clip, Projection WorldToClip, Projection ClipToWorld, Vector2I Size, bool Reflection, CloudBlueNoise.Cursor Noise);
    private readonly record struct Motion(Vector2 Drift, Vector2 Cell, Vector3 Sun, float Clock, float Flash,
        Vector3 FlashPosition, int Revision, JitterMode Jitter);

    [Export]
    public JitterMode JitterSampling
    {
        get => _jitterSampling;
        set => _jitterSampling = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public CloudRenderEffect()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostSky;
        AccessResolvedColor = true;
        AccessResolvedDepth = true;
    }

    internal void Invalidate() => _revision++;

    internal void Publish(ShaderMaterial sky, Godot.Environment environment, SeaCloudShadows.Snapshot shadows, OffshoreBeam beam = default)
    {
        var (values, textures) = _source.Capture(sky, shadows);
        var storm = sky.GetShaderParameter("storm_cell").AsVector4();
        var frame = new Frame(environment.GetRid(), environment.BackgroundEnergyMultiplier, values, textures,
            new(sky.GetShaderParameter("cloud_drift").AsVector2(), new(storm.X, storm.Y),
            sky.GetShaderParameter("solar_direction").AsVector3(), sky.GetShaderParameter("cloud_clock").AsSingle(),
            sky.GetShaderParameter("lightning").AsSingle(), sky.GetShaderParameter("lightning_cloud_km").AsVector3(),
            _revision, JitterSampling), beam);
        lock (_frameLock) _frame = frame;
    }

    internal void SetReflection(Rid previous, Rid current)
    {
        lock (_frameLock)
        {
            _reflections.Remove(previous);
            if (current.IsValid) _reflections.Add(current);
        }
    }

    public override void _RenderCallback(int stage, RenderData data)
    {
        var environment = data.GetEnvironment();
        Frame frame;
        bool reflection;
        lock (_frameLock)
        {
            frame = _frame;
            reflection = _reflections.Contains(environment);
        }
        if (frame == null || (environment != frame.Environment && !reflection)) return;
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        var size = buffers.GetInternalSize();
        if (size.X <= 0 || size.Y <= 0) return;
        using var scene = data.GetRenderSceneData();
        bool msaa = buffers.GetMsaa3D() != RenderingServer.ViewportMsaa.Disabled;
        var gpu = _gpu[msaa ? 1 : 0] ??= new CloudRenderGpu(_source, msaa, CameraFloats, frame.Values.Length);
        gpu.UploadWeather(frame.Values);
        uint globalFrame = (uint)Engine.GetFramesDrawn();
        PruneHistory(globalFrame);
        for (uint view = 0; view < buffers.GetViewCount(); view++)
            DrawView(gpu, buffers, scene, view, size, globalFrame, frame, reflection);
    }

    private void DrawView(CloudRenderGpu gpu, RenderSceneBuffersRD buffers, RenderSceneData scene, uint view,
        Vector2I size, uint globalFrame, Frame frame, bool reflection)
    {
        var key = buffers.GetColorLayer(view, false);
        var clip = scene.GetViewProjection(view);
        var eye = scene.GetCamTransform().TranslatedLocal(scene.GetViewEyeOffset(view));
        var worldToClip = clip * new Projection(eye.AffineInverse());
        var half = (size + Vector2I.One) / 2;
        bool hasPrevious = _history.TryGetValue(key, out var previous);
        bool reuse = hasPrevious && globalFrame - previous.GlobalFrame <= 1 && previous.Reflection == reflection
            && CanReuse(previous, frame.Weather, eye, clip, size);
        int sequence = reuse ? previous.Sequence + 1 : 0;
        var noise = hasPrevious ? previous.Noise.Advance(frame.Weather.Clock) : new CloudBlueNoise.Cursor(0, frame.Weather.Clock);
        var current = new ViewHistory(globalFrame, sequence, frame.Weather, eye, clip, worldToClip, worldToClip.Inverse(), size,
            reflection, noise);
        Span<float> camera = stackalloc float[CameraFloats];
        CameraConstants(camera, current, reuse ? previous : current, frame);
        CloudShaderSource.Copy(camera[68..], frame.Beam.Lens);
        CloudShaderSource.Copy(camera[72..], frame.Beam.Axis);
        CloudShaderSource.Copy(camera[76..], frame.Beam.Radiance);
        var first = gpu.Textures(buffers, half, view, 0, reflection);
        var second = gpu.Textures(buffers, half, view, 1, reflection);
        bool even = sequence % 2 == 0;
        gpu.Draw(buffers, view, half, camera, frame.Textures, even ? second : first, even ? first : second, reuse);
        _history[key] = current;
    }

    private static bool CanReuse(in ViewHistory previous, in Motion frame, Transform3D eye, Projection clip, Vector2I size)
    {
        return previous.Size == size && previous.Weather.Revision == frame.Revision
            && previous.Weather.Jitter == frame.Jitter
            && frame.Flash == previous.Weather.Flash && (frame.Flash <= 0f || frame.FlashPosition == previous.Weather.FlashPosition)
            && Mathf.Abs(frame.Clock - previous.Weather.Clock) <= 2f
            && frame.Drift.DistanceSquaredTo(previous.Weather.Drift) < 0.10f * 0.10f
            && frame.Cell.DistanceSquaredTo(previous.Weather.Cell) < 0.30f * 0.30f
            && (frame.Sun.IsZeroApprox() || previous.Weather.Sun.IsZeroApprox() || frame.Sun.Dot(previous.Weather.Sun) > 0.9994f)
            && eye.Origin.DistanceSquaredTo(previous.Eye.Origin) < CutDistanceSquared
            && eye.Basis.Z.Dot(previous.Eye.Basis.Z) > 0.80f
            && Mathf.Abs(clip.X.X - previous.Clip.X.X) < 0.08f
            && Mathf.Abs(clip.Y.Y - previous.Clip.Y.Y) < 0.08f
            && clip.W.W == previous.Clip.W.W;
    }

    private static void CameraConstants(Span<float> values, in ViewHistory current, in ViewHistory previous, Frame frame)
    {
        Matrix(values, current.ClipToWorld);
        Matrix(values[16..], previous.ClipToWorld);
        Matrix(values[32..], previous.WorldToClip);
        var a = current.Eye.Origin;
        var b = previous.Eye.Origin;
        CloudShaderSource.Copy(values[48..], new(a.X, a.Y, a.Z, 0));
        CloudShaderSource.Copy(values[52..], new(b.X, b.Y, b.Z, 0));
        var drift = current.Weather.Drift - previous.Weather.Drift;
        var cell = current.Weather.Cell - previous.Weather.Cell;
        CloudShaderSource.Copy(values[56..], new(drift.X, drift.Y, cell.X, cell.Y));
        CloudShaderSource.Copy(values[60..], new(current.Sequence % CloudBlueNoise.CheckerboardPhases, current.Noise.Slice,
            current.Weather.Jitter == JitterMode.SpatiotemporalBlueNoise ? 1f : 0f, current.Clip.W.W == 1f ? 1f : 0f));
        float beamLimitKm = frame.Beam.Active ? CloudLightingLimitKm(a, frame.Beam.Position) : 0f;
        CloudShaderSource.Copy(values[64..], new(frame.Background, current.Reflection ? 0f : 1f, beamLimitKm, 0));
    }

    private static float CloudLightingLimitKm(Vector3 observer, Vector3 lens)
    {
        const float reach = OffshoreBeam.ReachMeters;
        const float radius = OffshoreBeam.PupilRadiusMeters + OffshoreBeam.HaloSlope * reach;
        float capEdge = Mathf.Sqrt(reach * reach + radius * radius);
        return (capEdge + observer.DistanceTo(lens)) * KilometersPerMeter;
    }

    private static void Matrix(Span<float> destination, Projection matrix)
    {
        for (int i = 0; i < 4; i++) CloudShaderSource.Copy(destination[(4 * i)..], matrix[i]);
    }

    private void PruneHistory(uint frame)
    {
        if (frame - _lastSweep < KeepHistoryFrames) return;
        _lastSweep = frame;
        foreach (var (key, history) in _history)
            if (frame - history.GlobalFrame > KeepHistoryFrames) _history.Remove(key);
    }

    internal void ReleaseOnRenderThread()
    {
        lock (_frameLock) _frame = null;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            foreach (var renderer in _gpu) renderer?.Release();
            Array.Clear(_gpu);
            _history.Clear();
        }));
    }
}
