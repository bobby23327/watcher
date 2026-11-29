using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

internal sealed partial class VoyageReplayAudit : IDisposable
{
    private const int ScenePriority = 100_000;
    private const double SecondsToMilliseconds = 1000d;
    private const string Columns = "wall_ms,root_gpu_ms,physics_steps,active_bodies,collision_pairs,main_alloc_bytes,total_alloc_bytes,gc_pause_ms,gen0,gen1,gen2,waterline_visible,spray_emitting,reflection_atlases,render_wall_ms,root_render_cpu_ms,pipeline_draws,pipeline_surfaces,audio_active,audio_virtual,audio_peak,audio_dropped,audio_evicted";
    private readonly List<(string Name, Span Time)> _spans = new();
    private readonly StringBuilder _rows = new();
    private readonly CanvasLayer _waterline;
    private readonly GpuParticles3D _spray;
    private readonly Ocean _ocean;
    private readonly AcousticVoices _voices;
    private long _lastFrame;
    private long _lastAllocated, _lastTotalAllocated;
    private long _drawStarted;
    private double _renderWallMs;
    private TimeSpan _lastGcPause;
    private ulong _lastPhysics;

    internal VoyageReplayAudit(Main game)
    {
        var station = game.Station;
        var weather = station.Ocean;
        _ocean = weather.Sea;
        _voices = station.Audio.Voices;
        _spray = _ocean.GetNode<GpuParticles3D>("Spindrift");
        _waterline = station.GetNode<CanvasLayer>("Submersion/WaterlineView");
        var root = game.GetTree().Root;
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
        BoundAudio(station);
        RenderingServer.FramePreDraw += BeginDraw;
        RenderingServer.FramePostDraw += EndDraw;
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

    public void Dispose()
    {
        RenderingServer.FramePreDraw -= BeginDraw;
        RenderingServer.FramePostDraw -= EndDraw;
    }

    private void BeginDraw() => _drawStarted = Stopwatch.GetTimestamp();

    private void EndDraw() => _renderWallMs = Stopwatch.GetElapsedTime(_drawStarted).TotalMilliseconds;

    internal void Reset(long now)
    {
        _rows.Clear();
        _rows.Append(Columns);
        foreach (var (name, span) in _spans)
        {
            _rows.Append(',').Append(name).Append("_ms,").Append(name).Append("_alloc_bytes");
            span.Take();
        }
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
        foreach (var (_, span) in _spans)
        {
            var (milliseconds, bytes) = span.Take();
            _rows.Append(CultureInfo.InvariantCulture, $",{milliseconds:F3},{bytes}");
        }
        _rows.AppendLine();
        _lastFrame = now;
        _lastPhysics = physics;
        _lastAllocated = allocated;
        _lastTotalAllocated = totalAllocated;
        _lastGcPause = gcPause;
    }

    private void AppendRender(Rid viewport)
    {
        double cpu = viewport.IsValid ? RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport) : 0d;
        var draw = Performance.GetMonitor(Performance.Monitor.PipelineCompilationsDraw);
        var surface = Performance.GetMonitor(Performance.Monitor.PipelineCompilationsSurface);
        _rows.Append(CultureInfo.InvariantCulture, $",{_renderWallMs:F3},{cpu:F3},{draw},{surface}");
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
            var totals = (_elapsed * SecondsToMilliseconds / Stopwatch.Frequency, _allocated);
            _elapsed = _allocated = 0;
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
