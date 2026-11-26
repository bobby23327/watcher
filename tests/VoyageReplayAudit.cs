using Godot;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

internal sealed partial class VoyageReplayAudit
{
    private const int ScenePriority = 100_000;
    private const double SecondsToMilliseconds = 1000d;
    private const string Columns = "wall_ms,root_gpu_ms,physics_steps,active_bodies,collision_pairs,main_alloc_bytes,gen0,gen1,gen2,waterline_visible,spray_emitting,reflection_atlases";
    private readonly List<(string Name, Span Time)> _spans = new();
    private readonly StringBuilder _rows = new();
    private readonly CanvasLayer _waterline;
    private readonly GpuParticles3D _spray;
    private readonly Ocean _ocean;
    private long _lastFrame;
    private long _lastAllocated;
    private ulong _lastPhysics;

    internal VoyageReplayAudit(Main game)
    {
        var station = game.Station;
        var weather = station.Ocean;
        _ocean = weather.Sea;
        _spray = _ocean.GetNode<GpuParticles3D>("Spindrift");
        _waterline = station.GetNode<CanvasLayer>("Submersion/WaterlineView");
        var root = game.GetTree().Root;
        BoundScene(root, "process", false);
        BoundScene(root, "physics", true);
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

    internal void Reset(long now)
    {
        _rows.Clear();
        _rows.Append(Columns);
        foreach (var (name, span) in _spans)
        {
            _rows.Append(',').Append(name).Append("_ms");
            span.TakeMillis();
        }
        _rows.AppendLine();
        _lastFrame = now;
        _lastPhysics = Engine.GetPhysicsFrames();
        _lastAllocated = System.GC.GetAllocatedBytesForCurrentThread();
    }

    internal void Capture(long now, Rid viewport)
    {
        ulong physics = Engine.GetPhysicsFrames();
        long allocated = System.GC.GetAllocatedBytesForCurrentThread();
        double gpu = viewport.IsValid ? RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport) : 0d;
        var bodies = Performance.GetMonitor(Performance.Monitor.Physics3DActiveObjects);
        var pairs = Performance.GetMonitor(Performance.Monitor.Physics3DCollisionPairs);
        _rows.Append(CultureInfo.InvariantCulture,
            $"{Stopwatch.GetElapsedTime(_lastFrame, now).TotalMilliseconds:F3},{gpu:F3},{physics - _lastPhysics},{bodies},{pairs},{allocated - _lastAllocated}");
        _rows.Append(CultureInfo.InvariantCulture, $",{System.GC.CollectionCount(0)},{System.GC.CollectionCount(1)},{System.GC.CollectionCount(2)}");
        _rows.Append(CultureInfo.InvariantCulture, $",{(_waterline.Visible ? 1 : 0)},{(_spray.Emitting ? 1 : 0)},{_ocean.ReflectionAtlasBuilds}");
        foreach (var (_, span) in _spans)
            _rows.Append(CultureInfo.InvariantCulture, $",{span.TakeMillis():F3}");
        _rows.AppendLine();
        _lastFrame = now;
        _lastPhysics = physics;
        _lastAllocated = allocated;
    }

    internal void Write(string label)
    {
        string path = $"user://voyage-audit-{label}.csv";
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Write)
            ?? throw new System.IO.IOException($"Cannot write {path}: {FileAccess.GetOpenError()}.");
        file.StoreString(_rows.ToString());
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
        private long _start, _elapsed;

        internal void Stamp(bool start)
        {
            long now = Stopwatch.GetTimestamp();
            if (start) _start = now;
            else _elapsed += now - _start;
        }

        internal double TakeMillis()
        {
            double milliseconds = _elapsed * SecondsToMilliseconds / Stopwatch.Frequency;
            _elapsed = 0;
            return milliseconds;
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
