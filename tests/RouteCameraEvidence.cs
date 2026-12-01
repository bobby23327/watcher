using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

internal sealed class RouteCameraEvidence : IDisposable
{
    private const string OutputVariable = "WATCHER_ROUTE_CAMERA_OUTPUT";
    private const int PreviewWidth = 640;
    private readonly Main _game;
    private readonly Viewport _viewport;
    private readonly string _folder;
    private readonly StreamWriter _samples;
    private readonly Stopwatch _elapsed = Stopwatch.StartNew();
    private readonly Rid _viewRid;
    private double _lastFrameMs;

    internal static RouteCameraEvidence Open(Main game)
    {
        string folder = System.Environment.GetEnvironmentVariable(OutputVariable);
        if (string.IsNullOrEmpty(folder)) return null;
        if (!Path.IsPathFullyQualified(folder) || RenderingServer.GetRenderingDevice() == null)
            throw new ArgumentException($"{OutputVariable} requires an absolute directory and a graphics device.");
        return new RouteCameraEvidence(game, folder);
    }

    private RouteCameraEvidence(Main game, string folder)
    {
        _game = game;
        _viewport = game.GetViewport();
        _viewRid = _viewport.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(_viewRid, true);
        _folder = Directory.CreateDirectory(folder).FullName;
        _samples = new StreamWriter(Path.Combine(_folder, "route-camera.csv"));
        _samples.WriteLine("frame,physics_frame,elapsed_ms,feet_x,feet_y,feet_z,eye_x,eye_y,eye_z,front_x,front_y,front_z,up_x,up_y,up_z,fov_deg,on_floor,medium,movement,piloting,player_lens,chart_origin_x,chart_origin_z,unix_ms,wall_ms,root_gpu_ms,root_render_cpu_ms,render_video_bytes,render_texture_bytes,render_buffer_bytes,nodes,draw_calls,primitives");
        RenderingServer.FramePostDraw += RecordFrame;
    }

    private void RecordFrame()
    {
        var camera = ActiveCamera();
        var player = _game.Player;
        var feet = player.GlobalPosition;
        var pose = camera.GetGlobalTransformInterpolated();
        var eye = pose.Origin;
        var front = -pose.Basis.Z.Normalized();
        var up = pose.Basis.Y.Normalized();
        var origin = _game.Voyage.Origin;
        _samples.Write(FormattableString.Invariant(
            $"{Engine.GetProcessFrames()},{Engine.GetPhysicsFrames()},{_elapsed.Elapsed.TotalMilliseconds:F3},{feet.X:F4},{feet.Y:F4},{feet.Z:F4}"));
        _samples.Write(FormattableString.Invariant(
            $",{eye.X:F4},{eye.Y:F4},{eye.Z:F4},{front.X:F6},{front.Y:F6},{front.Z:F6},{up.X:F6},{up.Y:F6},{up.Z:F6},{camera.Fov:F3}"));
        _samples.Write(FormattableString.Invariant(
            $",{player.IsOnFloor()},{player.CurrentMedium},{player.CurrentMovement},{player.Piloting},{camera == player.Lens},{origin.X:F3},{origin.Y:F3}"));
        WriteFrameCounters();
    }

    private void WriteFrameCounters()
    {
        double now = _elapsed.Elapsed.TotalMilliseconds;
        double interval = _lastFrameMs > 0d ? now - _lastFrameMs : 0d;
        _lastFrameMs = now;
        var gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewRid);
        var cpu = RenderingServer.ViewportGetMeasuredRenderTimeCpu(_viewRid);
        var video = Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed);
        var textures = Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed);
        var buffers = Performance.GetMonitor(Performance.Monitor.RenderBufferMemUsed);
        int nodes = _game.GetTree().GetNodeCount();
        var draws = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
        var primitives = Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
        _samples.WriteLine(FormattableString.Invariant(
            $",{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},{interval:F3},{gpu:F3},{cpu:F3},{video:F0},{textures:F0},{buffers:F0},{nodes},{draws:F0},{primitives:F0}"));
    }

    private Camera3D ActiveCamera() => _viewport.GetCamera3D()
        ?? throw new InvalidOperationException("The running patrol has no active camera.");

    internal async Task Checkpoint(string label)
    {
        await _game.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(_viewport);
        if (image.GetWidth() > PreviewWidth)
            image.Resize(PreviewWidth, image.GetHeight() * PreviewWidth / image.GetWidth(), Image.Interpolation.Lanczos);
        ulong frame = Engine.GetProcessFrames();
        string path = Path.Combine(_folder, $"{frame:D7}-{label}.jpg");
        if (image.SaveJpg(path, 0.86f) != Error.Ok) throw new IOException($"Cannot save the camera checkpoint {path}.");
        GD.Print($"Route camera {label}: frame {frame}, native viewport {_viewport.GetTexture().GetSize()}, eye {ActiveCamera().GlobalPosition}.");
    }

    public void Dispose()
    {
        RenderingServer.FramePostDraw -= RecordFrame;
        RenderingServer.ViewportSetMeasureRenderTime(_viewRid, false);
        _samples.Dispose();
    }
}
