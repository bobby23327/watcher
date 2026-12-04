using Godot;
using System;
using System.Collections.Generic;
using System.Threading;

[Tool]
public partial class CloudRenderEffect : CompositorEffect
{
    public enum JitterMode
    {
        InterleavedGradient,
        SpatiotemporalBlueNoise,
    }

    [Flags]
    private enum TransientLight { None = 0, Discharge = 1, WallBeacon = 2, Aurora = 4, AuroraReset = 8 }

    // Matches TRACE_* in cloud_camera.gdshaderinc.
    internal enum TraceMode
    {
        Checkerboard, Full, Progressive,
    }

    internal enum HistoryReset
    {
        None, NewView, FrameGap, Reflection, Size, Weather, Jitter,
        CloudClock, CloudDrift, StormCell, Sun, Camera, Projection, CloudWall, RainField,
    }

    internal const int CameraFloats = 84;
    private const int PublicationSlots = 3;
    private const int HistoryBufferCount = 2;
    private const uint KeepHistoryFrames = 120;
    private const float CutDistanceSquared = 80f * 80f;
    private const float KilometersPerMeter = 0.001f;
    private static readonly StringName StormCell = "storm_cell";
    private static readonly StringName WallFront = "cloud_wall_front";
    private static readonly StringName Drift = "cloud_drift";
    private static readonly StringName Sun = "solar_direction";
    private static readonly StringName Clock = "cloud_clock";
    private static readonly StringName Lightning = "lightning";
    private static readonly StringName FlashCount = "storm_flash_count";
    private static readonly StringName AuroraParams = "aurora_params";
    private readonly CloudShaderSource _source = new();
    private readonly CloudShaderPrograms _programs;
    private readonly Dictionary<Rid, ViewHistory> _history = new();
    private readonly CloudRenderGpu[] _gpu = new CloudRenderGpu[2];
    private readonly object _frameLock = new();
    private readonly HashSet<Rid> _reflections = new();
    private readonly Frame[] _publications = new Frame[PublicationSlots];
    private Frame _frame;
    private Frame _renderingFrame;
    private long _publication;
    private int _revision;
    private uint _lastSweep;
    private JitterMode _jitterSampling;
    internal volatile bool CaptureGpuTimings;
    internal volatile bool CountTraceModes;
    private int _fullTraces, _checkerboardTraces;
    internal (int Full, int Checkerboard) TraceModes => (Volatile.Read(ref _fullTraces), Volatile.Read(ref _checkerboardTraces));

    private sealed class Frame(CloudShaderSource source)
    {
        internal readonly float[] Values = new float[source.ValueCount];
        internal readonly Rid[] Textures = new Rid[source.TextureCount];
        internal Rid Environment;
        internal float Background;
        internal Motion Weather;
        internal OffshoreBeam Beam;
        internal bool AuroraActive;
        internal long Publication;
    }
    private readonly record struct ViewHistory(uint GlobalFrame, uint Sequence, Motion Weather, Transform3D Eye,
        Projection Clip, Projection WorldToClip, Projection ClipToWorld, Vector2I Size, bool Reflection,
        bool AuroraActive, uint AuroraSlice, CloudRenderGpu.ViewPass[] Passes, CloudBlueNoise.PhaseSlices Noise);
    private readonly record struct Motion(Vector2 Drift, Vector2 Cell, Vector4 Wall, Vector3 Sun, float Clock, bool Discharge,
        int Revision, JitterMode Jitter, bool RainFieldEnabled);

    [Export]
    public JitterMode JitterSampling
    {
        get => _jitterSampling;
        set => _jitterSampling = Enum.IsDefined(value) ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public CloudRenderEffect()
    {
        if (RenderingServer.GetRenderingDevice() != null) _programs = CloudShaderPrograms.Load(_source);
        for (int i = 0; i < _publications.Length; i++) _publications[i] = new(_source);
        EffectCallbackType = EffectCallbackTypeEnum.PostSky;
        AccessResolvedColor = true;
        AccessResolvedDepth = true;
    }

    internal void Invalidate() => _revision++;

    internal void Publish(ShaderMaterial sky, Godot.Environment environment, SeaCloudShadows.Snapshot shadows, OffshoreBeam beam = default)
    {
        var frame = NextPublication();
        _source.Capture(sky, shadows, frame.Values, frame.Textures);
        var storm = sky.GetShaderParameter(StormCell).AsVector4();
        using var rain = sky.GetShaderParameter(CloudShaderSource.RainEnabled);
        frame.Environment = environment.GetRid();
        frame.Background = environment.BackgroundEnergyMultiplier;
        frame.Weather = new(sky.GetShaderParameter(Drift).AsVector2(), new(storm.X, storm.Y), sky.GetShaderParameter(WallFront).AsVector4(),
            sky.GetShaderParameter(Sun).AsVector3(), sky.GetShaderParameter(Clock).AsSingle(),
            Discharging(sky), _revision, JitterSampling, rain.AsBool());
        frame.Beam = beam;
        frame.AuroraActive = AuroraVisible(sky);
        frame.Publication = ++_publication;
        lock (_frameLock) _frame = frame;
    }

    private Frame NextPublication()
    {
        // A slot can be reused only when neither the current publication nor the render thread owns it.
        lock (_frameLock)
            foreach (var candidate in _publications)
                if (candidate != _frame && candidate != _renderingFrame) return candidate;
        throw new InvalidOperationException("No cloud capture slot is available.");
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
        var frame = AcquireFrame(data.GetEnvironment(), out bool reflection);
        if (frame == null) return;
        try { RenderFrame(data, frame, reflection); }
        finally { lock (_frameLock) _renderingFrame = null; }
    }

    private Frame AcquireFrame(Rid environment, out bool reflection)
    {
        lock (_frameLock)
        {
            reflection = _reflections.Contains(environment);
            if (_frame == null || (environment != _frame.Environment && !reflection)) return null;
            if (_renderingFrame != null) throw new InvalidOperationException("Cloud view callbacks must be serial.");
            return _renderingFrame = _frame;
        }
    }

    private void RenderFrame(RenderData data, Frame frame, bool reflection)
    {
        using var buffers = (RenderSceneBuffersRD)data.GetRenderSceneBuffers();
        var size = buffers.GetInternalSize();
        if (size.X <= 0 || size.Y <= 0 || !CloudRenderGpu.HasSkyPass(buffers)) return;
        using var scene = data.GetRenderSceneData();
        bool msaa = buffers.GetMsaa3D() != RenderingServer.ViewportMsaa.Disabled;
        var gpu = _gpu[msaa ? 1 : 0] ??= new CloudRenderGpu(_source, _programs, msaa, CameraFloats, frame.Values.Length);
        gpu.UploadWeather(frame.Values, frame.Publication);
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
        var reset = hasPrevious ? ResetReason(previous, frame.Weather, eye, clip, size, globalFrame, reflection)
            : HistoryReset.NewView;
        bool reuse = reset == HistoryReset.None;
        uint sequence = reuse ? previous.Sequence + 1 : 0;
        var mode = TraceFor(reset, half);
        int phase = mode == TraceMode.Full ? 0 : (int)(sequence % CloudBlueNoise.CheckerboardPhases);
        // Descriptor lifetimes follow the viewport attachments even when a camera cut resets the temporal sequence.
        var passes = previous.Passes ?? new CloudRenderGpu.ViewPass[HistoryBufferCount];
        // A reset restarts the noise sequence, so returning to an earlier view and clock repeats its samples.
        var noise = reuse ? previous.Noise.Advance(phase, frame.Weather.Clock) : new CloudBlueNoise.PhaseSlices(frame.Weather.Clock);
        bool auroraSnap = !reuse || eye.Basis.Z.Dot(previous.Eye.Basis.Z) < 0.96f;
        bool auroraReset = auroraSnap || !previous.AuroraActive || mode == TraceMode.Full;
        // Keep all four 2×2 checkerboard phases on the same STBN slice per cycle for spatial blue-noise cancellation.
        uint auroraSlice = frame.AuroraActive
            ? (auroraReset ? 0u : (phase == 0 ? (previous.AuroraSlice + 1u) & 31u : previous.AuroraSlice))
            : 0u;
        var current = new ViewHistory(globalFrame, sequence, frame.Weather, eye, clip, worldToClip, worldToClip.Inverse(),
            size, reflection, frame.AuroraActive, auroraSlice, passes, noise);
        Span<float> camera = stackalloc float[CameraFloats];
        CameraConstants(camera, current, reuse ? previous : current, frame, mode, phase,
            accumulate: reuse && Accumulates(previous, current), auroraReset);
        int output = (int)(sequence % HistoryBufferCount);
        if (CountTraceModes) CountTrace(mode);
        gpu.Draw(buffers, view, size, half, camera, frame.Textures, reflection, frame.AuroraActive, output, reset, CaptureGpuTimings, ref passes[output]);
        _history[key] = current;
    }

    private void CountTrace(TraceMode mode)
    {
        if (mode == TraceMode.Full) Interlocked.Increment(ref _fullTraces);
        else Interlocked.Increment(ref _checkerboardTraces);
    }

    // A still view under a frozen cloud clock repeats its jitter, so blending would only pull it toward the clip mean.
    // A moving view reprojects samples from neighbouring jitter, which accumulation averages instead of swimming.
    private static bool Accumulates(in ViewHistory previous, in ViewHistory current) =>
        current.Noise != previous.Noise || current.Eye != previous.Eye || current.Clip != previous.Clip;

    internal static TraceMode TraceFor(HistoryReset reset, Vector2I halfSize) => reset switch
    {
        // Every phase must exist for resolve to reconstruct a fresh lattice.
        _ when halfSize.X < 2 || halfSize.Y < 2 => TraceMode.Full,
        HistoryReset.None => TraceMode.Checkerboard,
        // These views may draw only once, so a progressive reset would never complete its cycle.
        HistoryReset.NewView or HistoryReset.FrameGap or HistoryReset.Reflection => TraceMode.Full,
        // A progressive reset costs one checkerboard phase and fills the rest over the next three frames.
        _ => TraceMode.Progressive,
    };

    private static bool Discharging(ShaderMaterial sky) =>
        sky.GetShaderParameter(Lightning).AsSingle() > 0f || sky.GetShaderParameter(FlashCount).AsInt32() > 0;

    private static bool AuroraVisible(ShaderMaterial sky)
    {
        using var aurora = sky.GetShaderParameter(AuroraParams);
        return aurora.VariantType == Variant.Type.Vector4 && aurora.AsVector4().X > AuroraState.VisibilityThreshold;
    }

    private static HistoryReset ResetReason(in ViewHistory previous, in Motion frame, Transform3D eye,
        Projection clip, Vector2I size, uint globalFrame, bool reflection)
    {
        const float MaxCloudClockDelta = 2f;
        const float MaxWallStrengthStep = 0.08f;
        const float MaxDriftSquared = 0.10f * 0.10f, MaxCellDriftSquared = 0.30f * 0.30f;
        const float MinSunCosine = 0.9994f, MinCameraCosine = 0.80f, MaxProjectionDelta = 0.08f;
        if (globalFrame - previous.GlobalFrame > 1) return HistoryReset.FrameGap;
        if (previous.Reflection != reflection) return HistoryReset.Reflection;
        if (previous.Size != size) return HistoryReset.Size;
        var old = previous.Weather;
        if (old.Revision != frame.Revision) return HistoryReset.Weather;
        if (old.Jitter != frame.Jitter) return HistoryReset.Jitter;
        if (old.RainFieldEnabled != frame.RainFieldEnabled) return HistoryReset.RainField;
        if (Mathf.Abs(frame.Wall.W - old.Wall.W) > MaxWallStrengthStep ||
            (frame.Wall.W > 0f && old.Wall.W > 0f && (frame.Wall.X != old.Wall.X
            || frame.Wall.Y != old.Wall.Y || Mathf.Abs(frame.Wall.Z - old.Wall.Z) > 0.10f))) return HistoryReset.CloudWall;
        if (!(Mathf.Abs(frame.Clock - old.Clock) <= MaxCloudClockDelta)) return HistoryReset.CloudClock;
        if (!(frame.Drift.DistanceSquaredTo(old.Drift) < MaxDriftSquared)) return HistoryReset.CloudDrift;
        if (!(frame.Cell.DistanceSquaredTo(old.Cell) < MaxCellDriftSquared)) return HistoryReset.StormCell;
        if (!(frame.Sun.IsZeroApprox() || old.Sun.IsZeroApprox() || frame.Sun.Dot(old.Sun) > MinSunCosine))
            return HistoryReset.Sun;
        if (!(eye.Origin.DistanceSquaredTo(previous.Eye.Origin) < CutDistanceSquared
            && eye.Basis.Z.Dot(previous.Eye.Basis.Z) > MinCameraCosine)) return HistoryReset.Camera;
        return Mathf.Abs(clip.X.X - previous.Clip.X.X) < MaxProjectionDelta
            && Mathf.Abs(clip.Y.Y - previous.Clip.Y.Y) < MaxProjectionDelta && clip.W.W == previous.Clip.W.W
            ? HistoryReset.None : HistoryReset.Projection;
    }

    private static void CameraConstants(Span<float> values, in ViewHistory current, in ViewHistory previous, Frame frame,
        TraceMode mode, int phase, bool accumulate, bool auroraReset)
    {
        Matrix(values, current.ClipToWorld);
        Matrix(values[16..], previous.ClipToWorld);
        Matrix(values[32..], previous.WorldToClip);
        var a = current.Eye.Origin;
        var b = previous.Eye.Origin;
        CloudShaderSource.Copy(values[48..], new(a.X, a.Y, a.Z, 0));
        CloudShaderSource.Copy(values[52..], new(b.X, b.Y, b.Z, current.AuroraSlice));
        var drift = current.Weather.Drift - previous.Weather.Drift;
        var cell = current.Weather.Cell - previous.Weather.Cell;
        CloudShaderSource.Copy(values[56..], new(drift.X, drift.Y, cell.X, cell.Y));
        CloudShaderSource.Copy(values[60..], new(phase, current.Noise.SliceIndices[phase],
            current.Weather.Jitter == JitterMode.SpatiotemporalBlueNoise ? 1f : 0f, current.Clip.W.W == 1f ? 1f : 0f));
        float beamLimitKm = frame.Beam.Active ? CloudLightingLimitKm(a, frame.Beam.Position) : 0f;
        CloudShaderSource.Copy(values[64..], new(frame.Background, current.Reflection ? 0f : 1f, beamLimitKm, (float)mode));
        CloudShaderSource.Copy(values[68..], frame.Beam.Lens);
        CloudShaderSource.Copy(values[72..], frame.Beam.Axis);
        CloudShaderSource.Copy(values[76..], frame.Beam.Radiance);
        float wallTravel = current.Weather.Wall.Z - previous.Weather.Wall.Z;
        var light = frame.Weather.Discharge ? TransientLight.Discharge : TransientLight.None;
        if (frame.Beam.Active && frame.Weather.Wall.W > 0f) light |= TransientLight.WallBeacon;
        if (frame.AuroraActive)
        {
            light |= TransientLight.Aurora;
            if (auroraReset) light |= TransientLight.AuroraReset;
        }
        CloudShaderSource.Copy(values[80..], new(wallTravel * current.Weather.Wall.X, wallTravel * current.Weather.Wall.Y,
            accumulate ? 1f : 0f, (float)light));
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
