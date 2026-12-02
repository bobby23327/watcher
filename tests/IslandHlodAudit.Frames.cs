using Godot;
using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

public partial class IslandHlodAudit
{
    private readonly record struct Counters(int Draws, int Primitives);

    private readonly record struct FrameSample(long UtcMilliseconds, double WallMs, double RenderWallMs,
        double RenderCpuMs, double RootGpuMs, Counters Total, Counters Visible, Counters Shadow, Counters Canvas, int Nodes)
    {
        internal const string Columns = "utc_ms,wall_ms,render_wall_ms,root_cpu_ms,root_gpu_ms,draw_calls,primitives," +
            "visible_draws,visible_primitives,shadow_draws,shadow_primitives,canvas_draws,canvas_primitives,nodes";

        internal string Row() => FormattableString.Invariant(
            $"{UtcMilliseconds},{WallMs:F4},{RenderWallMs:F4},{RenderCpuMs:F4},{RootGpuMs:F4},{Total.Draws},{Total.Primitives},{Visible.Draws},{Visible.Primitives},{Shadow.Draws},{Shadow.Primitives},{Canvas.Draws},{Canvas.Primitives},{Nodes}");
    }

    private sealed class FrameProbe : IDisposable
    {
        private readonly Window _window;
        private readonly Rid _viewport;
        private long _beginDraw;
        private long _lastDraw;
        private double _wallMs;
        private double _renderWallMs;

        internal FrameProbe(Window window)
        {
            _window = window;
            _viewport = window.GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(_viewport, true);
            RenderingServer.FramePreDraw += BeginDraw;
            RenderingServer.FramePostDraw += EndDraw;
        }

        private void BeginDraw() => _beginDraw = Stopwatch.GetTimestamp();

        private void EndDraw()
        {
            long now = Stopwatch.GetTimestamp();
            _wallMs = _lastDraw > 0 ? Stopwatch.GetElapsedTime(_lastDraw, now).TotalMilliseconds : 0d;
            _renderWallMs = Stopwatch.GetElapsedTime(_beginDraw, now).TotalMilliseconds;
            _lastDraw = now;
        }

        internal FrameSample Read()
        {
            var total = new Counters((int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame),
                (int)Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame));
            return new(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _wallMs, _renderWallMs,
                RenderingServer.ViewportGetMeasuredRenderTimeCpu(_viewport),
                RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewport), total,
                ReadPass(Viewport.RenderInfoType.Visible), ReadPass(Viewport.RenderInfoType.Shadow),
                ReadPass(Viewport.RenderInfoType.Canvas), (int)Performance.GetMonitor(Performance.Monitor.ObjectNodeCount));
        }

        private Counters ReadPass(Viewport.RenderInfoType pass) => new(
            _window.GetRenderInfo(pass, Viewport.RenderInfo.DrawCallsInFrame),
            _window.GetRenderInfo(pass, Viewport.RenderInfo.PrimitivesInFrame));

        public void Dispose()
        {
            RenderingServer.FramePreDraw -= BeginDraw;
            RenderingServer.FramePostDraw -= EndDraw;
            RenderingServer.ViewportSetMeasureRenderTime(_viewport, false);
        }
    }

    private static string DescribeSamples(FrameSample[] samples)
    {
        var wall = samples.Select(static frame => frame.WallMs).Order().ToArray();
        var gpu = samples.Select(static frame => frame.RootGpuMs).Order().ToArray();
        return FormattableString.Invariant(
            $"{wall.Average():F4},{Percentile(wall, .5):F4},{Percentile(wall, .95):F4},{Percentile(wall, .99):F4},{wall[^1]:F4},{Percentile(gpu, .5):F4},{Percentile(gpu, .95):F4},{Percentile(gpu, .99):F4},{gpu[^1]:F4}");
    }

    private static double Percentile(double[] sorted, double percentile) => sorted[(int)Math.Ceiling(sorted.Length * percentile) - 1];

    private static void AppendState(StringBuilder target, double elapsedMs, Presentation state) =>
        target.Append(CultureInfo.InvariantCulture,
            $"{elapsedMs:F3},{Engine.GetPhysicsFrames()},{Engine.GetProcessFrames()},{state.Desired},{state.Displayed},{state.NearReady},{state.MidReady},{state.FarReady},{state.IsTransitioning},{state.MidCoverage:F5}");
}
