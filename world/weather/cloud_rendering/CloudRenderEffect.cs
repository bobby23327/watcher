using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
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

    // Matches the shaft history flags in cloud_camera.gdshaderinc.
    [Flags]
    private enum ShaftHistory { None = 0, Current = 1, Previous = 2 }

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

    internal const int CameraFloats = 88;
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
    private readonly HashSet<ulong> _cloudBuffers = new();
    private readonly HashSet<ulong> _auroraBuffers = new();
    private CloudComputePrograms _compute;
    private readonly object _frameLock = new();
    private readonly HashSet<Rid> _reflections = new();
    private readonly Frame[] _publications = new Frame[PublicationSlots];
    private Frame _frame;
    private Frame _renderingFrame;
    private CloudShaderSource.State _weatherState;
    private Action<CloudShaderSource.State> _publishWeather;
    private long _publication;
    private int _revision;
    private int _auroraRevision;
    private uint _lastSweep;
    private uint _auroraGeneration;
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
        internal bool ShaftsActive;
        internal bool AuroraActive;
        internal float AuroraClock;
        internal int AuroraRevision;
        internal long Publication;
        internal long ValueVersion, TextureVersion;
    }
    private readonly record struct ViewHistory(uint GlobalFrame, uint Sequence, Motion Weather, Transform3D Eye,
        Projection Clip, Projection WorldToClip, Projection ClipToWorld, Vector2I Size, bool Reflection,
        bool AuroraActive, float AuroraClock, int AuroraRevision, uint AuroraSlice, uint AuroraGeneration,
        bool ShaftsActive, CloudRenderGpu.ViewPass[] Passes, CloudBlueNoise.PhaseSlices Noise);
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

    internal void InvalidateAurora() => _auroraRevision++;

    internal CloudShaderSource.State TrackWeather(ShaderMaterial sky, Action<CloudShaderSource.State> publishWeather)
    {
        _publishWeather = publishWeather;
        return _weatherState = _source.Track(sky);
    }

    internal void Publish(ShaderMaterial sky, Godot.Environment environment, SeaCloudShadows.Snapshot shadows, OffshoreBeam beam = default)
    {
        var frame = NextPublication(out var previous);
        bool changed = _weatherState == null ? CaptureMaterial(sky, shadows, frame, previous) : CopyWeather(shadows, frame, previous);
        frame.Environment = environment.GetRid();
        frame.Background = environment.BackgroundEnergyMultiplier;
        frame.Weather = ReadMotion(frame.Values);
        frame.Beam = beam;
        frame.ShaftsActive = shadows.Active;
        var aurora = _source.ReadVector(frame.Values, AuroraParams);
        frame.AuroraActive = aurora.X > AuroraState.VisibilityThreshold;
        frame.AuroraClock = aurora.Z;
        frame.AuroraRevision = _auroraRevision;
        frame.Publication = changed ? ++_publication : previous.Publication;
        lock (_frameLock) _frame = frame;
        if (previous?.AuroraActive == true && !frame.AuroraActive)
            RenderingServer.CallOnRenderThread(Callable.From(ReleaseInactiveAuroraHistory));
    }

    private bool CaptureMaterial(ShaderMaterial sky, SeaCloudShadows.Snapshot shadows, Frame frame, Frame previous)
    {
        _source.Capture(sky, shadows, frame.Values, frame.Textures);
        return previous == null || !MemoryMarshal.AsBytes(frame.Values.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(previous.Values.AsSpan()));
    }

    private bool CopyWeather(SeaCloudShadows.Snapshot shadows, Frame frame, Frame previous)
    {
        var state = _weatherState;
        _publishWeather(state);
        state.UpdateShadows(shadows);
        if (frame.ValueVersion != state.ValueVersion)
        {
            state.Values.AsSpan().CopyTo(frame.Values);
            frame.ValueVersion = state.ValueVersion;
        }
        if (frame.TextureVersion != state.TextureVersion)
        {
            state.Textures.AsSpan().CopyTo(frame.Textures);
            frame.TextureVersion = state.TextureVersion;
        }
        return frame.ValueVersion != previous?.ValueVersion;
    }

    private Motion ReadMotion(float[] values)
    {
        var storm = _source.ReadVector(values, StormCell);
        var drift = _source.ReadVector(values, Drift);
        var sun = _source.ReadVector(values, Sun);
        bool discharge = _source.ReadScalar(values, Lightning) > 0f || ReadInt(values, FlashCount) > 0;
        return new(new(drift.X, drift.Y), new(storm.X, storm.Y), _source.ReadVector(values, WallFront),
            new(sun.X, sun.Y, sun.Z), _source.ReadScalar(values, Clock), discharge, _revision, JitterSampling,
            ReadInt(values, CloudShaderSource.RainEnabled) != 0);
    }

    private int ReadInt(float[] values, StringName name) => BitConverter.SingleToInt32Bits(_source.ReadScalar(values, name));

    private Frame NextPublication(out Frame previous)
    {
        // A slot can be reused only when neither the current publication nor the render thread owns it.
        lock (_frameLock)
        {
            previous = _frame;
            foreach (var candidate in _publications)
                if (candidate != _frame && candidate != _renderingFrame) return candidate;
        }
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
        if (!frame.AuroraActive) ReleaseAuroraHistory();
        using var buffers = data.GetRenderSceneBuffers() as RenderSceneBuffersRD;
        if (buffers == null) return;
        var size = buffers.GetInternalSize();
        if (size.X <= 0 || size.Y <= 0 || buffers.GetViewCount() == 0 || !CloudRenderGpu.HasSkyPass(buffers)) return;
        using var scene = data.GetRenderSceneData();
        if (scene == null) return;
        bool msaa = buffers.GetMsaa3D() != RenderingServer.ViewportMsaa.Disabled;
        var device = RenderingServer.GetRenderingDevice();
        _compute ??= new(device, _programs, CloudRenderGpu.SupportsCompactHistory(device), frame.Values.Length);
        var gpu = _gpu[msaa ? 1 : 0] ??= new CloudRenderGpu(_source, _programs, msaa, CameraFloats, frame.Values.Length, _compute);
        gpu.UploadWeather(frame.Values, frame.Publication);
        uint globalFrame = (uint)Engine.GetFramesDrawn();
        PruneHistory(globalFrame);
        ulong bufferId = buffers.GetInstanceId();
        _cloudBuffers.Add(bufferId);
        if (frame.AuroraActive) _auroraBuffers.Add(bufferId);
        for (uint view = 0; view < buffers.GetViewCount(); view++)
            DrawView(gpu, buffers, scene, view, size, globalFrame, frame, reflection, msaa);
    }

    private void DrawView(CloudRenderGpu gpu, RenderSceneBuffersRD buffers, RenderSceneData scene, uint view,
        Vector2I size, uint globalFrame, Frame frame, bool reflection, bool msaa)
    {
        var key = buffers.GetColorLayer(view, false);
        if (!key.IsValid) return;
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
        bool auroraReset = ResetAurora(previous, frame, eye, mode, reuse);
        // Keep all four 2×2 checkerboard phases on the same STBN slice per cycle for spatial blue-noise cancellation.
        uint auroraSlice = frame.AuroraActive
            ? (auroraReset ? 0u : (phase == 0 ? (previous.AuroraSlice + 1u) & 31u : previous.AuroraSlice))
            : 0u;
        var current = new ViewHistory(globalFrame, sequence, frame.Weather, eye, clip, worldToClip, worldToClip.Inverse(),
            size, reflection, frame.AuroraActive, frame.AuroraClock, frame.AuroraRevision, auroraSlice, _auroraGeneration,
            !reflection && frame.ShaftsActive, passes, noise);
        if (SubmitView(gpu, buffers, view, frame, current, previous, mode, phase, reset, msaa, auroraReset))
            _history[key] = current;
    }

    private bool ResetAurora(in ViewHistory previous, Frame frame, Transform3D eye, TraceMode mode, bool reuse)
    {
        const float AuroraCutCosine = 0.96f;
        return !reuse || eye.Basis.Z.Dot(previous.Eye.Basis.Z) < AuroraCutCosine
            || !previous.AuroraActive || mode == TraceMode.Full || previous.AuroraRevision != frame.AuroraRevision
            || !AuroraClockContinues(previous.AuroraClock, frame.AuroraClock) || previous.AuroraGeneration != _auroraGeneration;
    }

    private bool SubmitView(CloudRenderGpu gpu, RenderSceneBuffersRD buffers, uint view, Frame frame,
        in ViewHistory current, in ViewHistory previous, TraceMode mode, int phase, HistoryReset reset, bool msaa, bool auroraReset)
    {
        bool reuse = reset == HistoryReset.None;
        Span<float> camera = stackalloc float[CameraFloats];
        CameraConstants(camera, current, reuse ? previous : current, frame, mode, phase,
            accumulate: reuse && Accumulates(previous, current), auroraReset);
        var shafts = current.ShaftsActive ? ShaftHistory.Current : ShaftHistory.None;
        if (reuse && previous.ShaftsActive) shafts |= ShaftHistory.Previous;
        CloudShaderSource.Copy(camera[84..], new(current.Size.X, current.Size.Y, msaa ? 1f : 0f, (float)shafts));
        int output = (int)(current.Sequence % HistoryBufferCount);
        var half = (current.Size + Vector2I.One) / 2;
        if (!gpu.Draw(buffers, view, current.Size, half, camera, frame.Textures, current.Reflection, frame.AuroraActive,
            output, reset, CaptureGpuTimings, ref current.Passes[output])) return false;
        if (CountTraceModes) CountTrace(mode);
        return true;
    }

    internal static bool AuroraClockContinues(float previous, float current)
    {
        const float MaxAuroraClockStep = 2f;
        return current >= previous && current - previous <= MaxAuroraClockStep;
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
        _cloudBuffers.RemoveWhere(static id => !GodotObject.IsInstanceIdValid(id));
        _auroraBuffers.RemoveWhere(static id => !GodotObject.IsInstanceIdValid(id));
    }

    private void ReleaseAuroraHistory()
    {
        if (_auroraBuffers.Count == 0) return;
        ClearContexts(_auroraBuffers, CloudRenderGpu.ReleaseAurora);
        _auroraGeneration++;
    }

    private static void ClearContexts(HashSet<ulong> owners, Action<RenderSceneBuffersRD> clear)
    {
        foreach (ulong id in owners)
        {
            if (!GodotObject.IsInstanceIdValid(id)) continue;
            using var buffers = GodotObject.InstanceFromId(id) as RenderSceneBuffersRD;
            if (buffers != null) clear(buffers);
        }
        owners.Clear();
    }

    private void ReleaseInactiveAuroraHistory()
    {
        lock (_frameLock)
            if (_frame?.AuroraActive == true) return;
        ReleaseAuroraHistory();
    }

    internal void ReleaseOnRenderThread()
    {
        lock (_frameLock) _frame = null;
        RenderingServer.CallOnRenderThread(Callable.From(() =>
        {
            ReleaseAuroraHistory();
            ClearContexts(_cloudBuffers, CloudRenderGpu.ReleaseClouds);
            foreach (var renderer in _gpu) renderer?.Release();
            Array.Clear(_gpu);
            _compute?.Release();
            _compute = null;
            _history.Clear();
        }));
    }
}
