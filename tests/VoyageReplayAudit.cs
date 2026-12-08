using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;

internal sealed partial class VoyageReplayAudit : IDisposable
{
    private const int ScenePriority = 100_000;
    private const double SecondsToMilliseconds = 1000d;
    private const string Columns = "wall_ms,root_gpu_ms,physics_steps,active_bodies,collision_pairs,main_alloc_bytes,total_alloc_bytes,gc_pause_ms,gen0,gen1,gen2,waterline_visible,spray_emitting,reflection_atlases,render_wall_ms,root_render_cpu_ms,pipeline_draws,pipeline_surfaces,pipeline_canvas,audio_active,audio_virtual,audio_peak,audio_dropped,audio_evicted,unix_ms,render_video_bytes,render_texture_bytes,render_buffer_bytes,gc_heap_at_last_collection_bytes"
        + ",nodes,draw_calls,primitives,root_visible_draws,root_visible_primitives,root_shadow_draws,root_shadow_primitives,paint_retire_pending";
    private const string StreamingColumns = ",coast_stream_last_tick_ms,coast_install_peak_ms";
    private readonly List<(string Name, Span Time)> _spans = new();
    private readonly StringBuilder _rows = new();
    private readonly CanvasLayer _waterline;
    private readonly GpuParticles3D _spray;
    private readonly Ocean _ocean;
    private readonly AcousticVoices _voices;
    private readonly ModelPaint _modelPaint;
    private readonly VoyageStreaming _coastStreaming;
    private long _lastFrame;
    private long _lastAllocated, _lastTotalAllocated;
    private long _drawStarted;
    private long _drawFinished;
    private ulong _drawFrame;
    private double _renderWallMs;
    private TimeSpan _lastGcPause;
    private ulong _lastPhysics;
    private RenderTrace _renderTrace;
    private FftSea _fft;

    internal VoyageReplayAudit(Main game, bool traceCallbacks = false, bool timePostSky = false)
    {
        var station = game.Station;
        var weather = station.Ocean;
        _ocean = weather.Sea;
        _voices = station.Audio.Voices;
        _spray = _ocean.GetNode<GpuParticles3D>("Spindrift");
        _waterline = station.GetNode<CanvasLayer>("Submersion/WaterlineView");
        var root = game.GetTree().Root;
        _modelPaint = root.GetNode<ModelPaint>(nameof(ModelPaint));
        _coastStreaming = game.Voyage.GetNode<VoyageStreaming>("Sectors");
        BoundPatrol(root, game, station, weather);
        BoundAudio(station);
        if (timePostSky) MeasurePostSky(weather.GetNode<MaritimeLight>("MaritimeAir"));
        if (traceCallbacks)
        {
            BoundLaunchCallbacks(root);
            BindOceanStages();
            BindFftSnapshots();
            _renderTrace = new(game.Player.Lens, AddSpan);
        }
        RenderingServer.FramePreDraw += BeginDraw;
        RenderingServer.FramePostDraw += EndDraw;
    }

    private void BoundPatrol(Window root, Main game, WatchStation station, Node weather)
    {
        BoundScene(root, "process", false);
        BoundScene(root, "physics", true);
        BoundNode(station, "station", false);
        BoundNode(weather, "weather", false);
        BoundNode(_ocean, "ocean", false);
        BoundNode(station.GetNode("Submersion"), "submersion", false);
        BoundNode(weather.GetNode("Gulls"), "gulls", true);
        BoundNode(station.GetNode("SurfaceRain/Splashes"), "rain_splashes", true);
        BoundNode(station.GetNode("SceneWind"), "wind", false);
        BoundNode(game.Voyage, "voyage", false);
        BoundNode(game.Voyage, "boat_physics", true);
        BoundNode(game.Player, "player_physics", true);
    }

    private void BoundAudio(WatchStation station)
    {
        var soundscape = station.Coast.Soundscape;
        BoundNode(soundscape, "audio_beds", false);
        BoundNode(station.Audio, "audio_listener", false);
        BoundNode(soundscape.GetNode("Thunder"), "audio_thunder", false);
        BoundNode(station.GetNode("RainSoundscape"), "audio_rain", true);
        if (soundscape.GetNodeOrNull("ShoreAcoustics") is { } shore) BoundNode(shore, "audio_shore", false);
    }

    private void BoundLaunchCallbacks(Node root)
    {
        var callbacks = new List<Node>();
        CollectProcessNodes(root, callbacks);
        foreach (var node in callbacks)
        {
            string path = node.GetPath().ToString().Replace(',', '_');
            BoundNode(node, path, false);
        }
    }

    private static void CollectProcessNodes(Node node, List<Node> callbacks)
    {
        if (node is Edge) return;
        if (node.GetParent() != null && node.IsProcessing()) callbacks.Add(node);
        foreach (var child in node.GetChildren()) CollectProcessNodes(child, callbacks);
    }

    private void BindOceanStages()
    {
        var stages = Enum.GetValues<Ocean.UpdateStage>();
        var spans = new Span[stages.Length];
        foreach (var stage in stages) spans[(int)stage] = AddSpan($"sea_{stage}");
        _ocean.UpdateMeasured = (stage, ticks) => spans[(int)stage].Record(ticks);
    }

    private void BindFftSnapshots()
    {
        _fft = _ocean.GetNode<FftSea>("FFTSea");
        var stages = Enum.GetValues<FftSea.SnapshotStage>();
        var spans = new Span[stages.Length];
        foreach (var stage in stages) spans[(int)stage] = AddSpan($"fft_{stage}");
        _fft.SnapshotMeasured = (stage, ticks) => spans[(int)stage].RecordConcurrent(ticks);
    }

    public void Dispose()
    {
        _ocean.UpdateMeasured = null;
        if (_fft != null) _fft.SnapshotMeasured = null;
        RenderingServer.FramePreDraw -= BeginDraw;
        RenderingServer.FramePostDraw -= EndDraw;
        _renderTrace?.Dispose();
    }

    private void BeginDraw()
    {
        _drawStarted = Stopwatch.GetTimestamp();
        _renderTrace?.Reset();
    }

    private void EndDraw()
    {
        long end = Stopwatch.GetTimestamp();
        _renderWallMs = Stopwatch.GetElapsedTime(_drawStarted, end).TotalMilliseconds;
        if (_renderTrace != null)
        {
            _drawFinished = end;
            _drawFrame = Engine.GetProcessFrames();
        }
        _renderTrace?.Record(_drawStarted, end);
        if (_postSkyDevice != null) RenderingServer.CallOnRenderThread(Callable.From(ReadPostSky));
    }

    internal void Reset(long now)
    {
        _rows.Clear();
        _rows.Append(Columns);
        if (_renderTrace != null) _rows.Append(",frame_end_qpc,draw_begin_qpc,draw_end_qpc,draw_frame");
        foreach (var (name, span) in _spans)
        {
            _rows.Append(',').Append(name).Append("_ms,").Append(name).Append("_alloc_bytes");
            span.Take();
        }
        _rows.Append(StreamingColumns);
        if (_postSkyDevice != null) _rows.Append(PostSkyColumns);
        _rows.AppendLine();
        _lastFrame = now;
        _lastPhysics = Engine.GetPhysicsFrames();
        _lastAllocated = GC.GetAllocatedBytesForCurrentThread();
        _lastTotalAllocated = GC.GetTotalAllocatedBytes();
        _lastGcPause = GC.GetTotalPauseDuration();
    }

    internal void Capture(long now, Rid viewport)
    {
        ulong physics = Engine.GetPhysicsFrames();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long totalAllocated = GC.GetTotalAllocatedBytes();
        TimeSpan gcPause = GC.GetTotalPauseDuration();
        double gpu = viewport.IsValid ? RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport) : 0d;
        var bodies = Performance.GetMonitor(Performance.Monitor.Physics3DActiveObjects);
        var pairs = Performance.GetMonitor(Performance.Monitor.Physics3DCollisionPairs);
        _rows.Append(CultureInfo.InvariantCulture,
            $"{Stopwatch.GetElapsedTime(_lastFrame, now).TotalMilliseconds:F3},{gpu:F3},{physics - _lastPhysics},{bodies},{pairs},{allocated - _lastAllocated}");
        _rows.Append(CultureInfo.InvariantCulture, $",{totalAllocated - _lastTotalAllocated},{(gcPause - _lastGcPause).TotalMilliseconds:F3}");
        _rows.Append(CultureInfo.InvariantCulture, $",{GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)}");
        _rows.Append(CultureInfo.InvariantCulture, $",{(_waterline.Visible ? 1 : 0)},{(_spray.Emitting ? 1 : 0)},{_ocean.ReflectionAtlasBuilds}");
        AppendRender(viewport);
        _rows.Append(CultureInfo.InvariantCulture,
            $",{_voices.ActiveCount},{_voices.VirtualCount},{_voices.Peak},{_voices.Dropped},{_voices.Evicted}");
        AppendMemoryCounters();
        AppendGeometry(viewport);
        if (_renderTrace != null) _rows.Append(CultureInfo.InvariantCulture, $",{now},{_drawStarted},{_drawFinished},{_drawFrame}");
        AppendSpans();
        AppendStreaming();
        if (_postSkyDevice != null) AppendPostSky();
        _rows.AppendLine();
        _lastFrame = now;
        _lastPhysics = physics;
        _lastAllocated = allocated;
        _lastTotalAllocated = totalAllocated;
        _lastGcPause = gcPause;
    }

    private void AppendSpans()
    {
        foreach (var (_, span) in _spans)
        {
            var (milliseconds, bytes) = span.Take();
            _rows.Append(CultureInfo.InvariantCulture, $",{milliseconds:F3},{bytes}");
        }
    }

    private void AppendStreaming()
    {
        // The legacy boat_physics span includes the streamer. Its install metric is a running peak.
        var metrics = _coastStreaming.Metrics;
        _rows.Append(CultureInfo.InvariantCulture, $",{metrics.MainThreadMillis:F3},{metrics.PeakInstallMillis:F3}");
    }

    private void AppendMemoryCounters()
    {
        double video = Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed);
        double textures = Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed);
        double buffers = Performance.GetMonitor(Performance.Monitor.RenderBufferMemUsed);
        long heap = GC.GetGCMemoryInfo().HeapSizeBytes;
        _rows.Append(CultureInfo.InvariantCulture,
            $",{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},{video:F0},{textures:F0},{buffers:F0},{heap}");
    }

    private void AppendRender(Rid viewport)
    {
        double cpu = viewport.IsValid ? RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport) : 0d;
        var draw = Performance.GetMonitor(Performance.Monitor.PipelineCompilationsDraw);
        var surface = Performance.GetMonitor(Performance.Monitor.PipelineCompilationsSurface);
        var canvas = Performance.GetMonitor(Performance.Monitor.PipelineCompilationsCanvas);
        _rows.Append(CultureInfo.InvariantCulture, $",{_renderWallMs:F3},{cpu:F3},{draw},{surface},{canvas}");
    }

    private void AppendGeometry(Rid viewport)
    {
        var nodes = Performance.GetMonitor(Performance.Monitor.ObjectNodeCount);
        var draws = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        var primitives = Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        _rows.Append(CultureInfo.InvariantCulture, $",{nodes},{draws},{primitives}");
        AppendViewportGeometry(viewport, RenderingServer.ViewportRenderInfoType.Visible);
        AppendViewportGeometry(viewport, RenderingServer.ViewportRenderInfoType.Shadow);
        _rows.Append(CultureInfo.InvariantCulture, $",{_modelPaint.PendingRetirements}");
    }

    private void AppendViewportGeometry(Rid viewport, RenderingServer.ViewportRenderInfoType pass)
    {
        int draws = viewport.IsValid
            ? RenderingServer.ViewportGetRenderInfo(viewport, pass, RenderingServer.ViewportRenderInfo.DrawCallsInFrame) : 0;
        int primitives = viewport.IsValid
            ? RenderingServer.ViewportGetRenderInfo(viewport, pass, RenderingServer.ViewportRenderInfo.PrimitivesInFrame) : 0;
        _rows.Append(CultureInfo.InvariantCulture, $",{draws},{primitives}");
    }

    internal void Write(string path)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write)
            ?? throw new System.IO.IOException($"Cannot write {path}: {FileAccess.GetOpenError()}.");
        file.StoreString(_rows.ToString());
    }

    internal void DiscardInitialFrames(int count)
    {
        if (count == 0) return;
        int line = 0, start = 0, end = 0, offset = 0;
        foreach (var chunk in _rows.GetChunks())
        {
            foreach (char character in chunk.Span)
            {
                offset++;
                if (character != '\n') continue;
                if (line == 0) start = offset;
                if (line++ == count) { end = offset; break; }
            }
            if (end != 0) break;
        }
        if (end == 0) throw new InvalidOperationException("The frame audit ended before the selected interval.");
        _rows.Remove(start, end - start);
    }

    private void BoundScene(Node root, string name, bool physics)
    {
        var span = AddSpan(name);
        AddEdge(root, -ScenePriority, span, physics, true);
        AddEdge(root, ScenePriority, span, physics, false);
    }

    private void BoundNode(Node node, string name, bool physics)
    {
        var span = AddSpan(name);
        int priority = physics ? node.ProcessPhysicsPriority : node.ProcessPriority;
        Node parent = node.GetParent();
        parent.MoveChild(AddEdge(parent, priority, span, physics, true), node.GetIndex());
        node.MoveChild(AddEdge(node, priority, span, physics, false), 0);
    }

    private Span AddSpan(string name)
    {
        var span = new Span();
        _spans.Add((name, span));
        return span;
    }

    private static Edge AddEdge(Node parent, int priority, Span span, bool physics, bool start)
    {
        var edge = new Edge { ProcessPriority = priority, ProcessPhysicsPriority = priority, ProcessMode = Node.ProcessModeEnum.Always,
            Timing = span, Opening = start };
        parent.AddChild(edge);
        edge.SetProcess(!physics);
        edge.SetPhysicsProcess(physics);
        return edge;
    }

    internal sealed class Span
    {
        private long _start, _elapsed, _startAllocated, _allocated;

        internal void Record(long ticks) => _elapsed += ticks;
        internal void RecordConcurrent(long ticks) => Interlocked.Add(ref _elapsed, ticks);

        internal void Stamp(bool start)
        {
            long now = Stopwatch.GetTimestamp();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            if (start)
            {
                _start = now;
                _startAllocated = allocated;
            }
            else
            {
                _elapsed += now - _start;
                _allocated += allocated - _startAllocated;
            }
        }

        internal (double Milliseconds, long Bytes) Take()
        {
            var elapsed = Interlocked.Exchange(ref _elapsed, 0L);
            var totals = (elapsed * SecondsToMilliseconds / Stopwatch.Frequency, _allocated);
            _allocated = 0;
            return totals;
        }
    }

    private partial class Edge : Node
    {
        internal Span Timing;
        internal bool Opening;

        public override void _Process(double delta) => Timing.Stamp(Opening);
        public override void _PhysicsProcess(double delta) => Timing.Stamp(Opening);
    }
}
