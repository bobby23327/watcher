using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const string WallOutputVariable = "WATCHER_WALL_REPLAY_OUTPUT";
    private const string OffshoreOutputVariable = "WATCHER_OFFSHORE_REPLAY_OUTPUT";
    private const double ColdReadingHardLimitSeconds = 600d;
    private const ulong MinimumStartupPhysicsFrames = 60;
    private static string _wallOutputRoot;
    private long _sceneLoadStarted;
    private ulong _sceneLoadPhysics;

    private void BeginReplaySetup()
    {
        _sceneLoadStarted = Stopwatch.GetTimestamp();
        _sceneLoadPhysics = Engine.GetPhysicsFrames();
        string variable = HasOption("offshore-probe") ? OffshoreOutputVariable : WallOutputVariable;
        string requested = HasOption("cloud-wall") || HasOption("offshore-probe") || HasOption("sea-visibility")
            ? System.Environment.GetEnvironmentVariable(variable) : null;
        _wallOutputRoot = null;
        if (string.IsNullOrEmpty(requested)) return;
        if (!Path.IsPathFullyQualified(requested))
            throw new ArgumentException($"{variable} must be an absolute filesystem directory.");
        _wallOutputRoot = Path.GetFullPath(requested);
        Directory.CreateDirectory(_wallOutputRoot);
    }

    private static string ReplayOutputPath(string relative) =>
        _wallOutputRoot == null ? "user://" + relative : Path.Combine(_wallOutputRoot, relative).Replace('\\', '/');

    private void CaptureReplayReference(string label)
    {
        using var linear = Root.GetTexture().GetImage();
        if (linear.GetFormat() is not (Image.Format.Rgbh or Image.Format.Rgbah))
            throw new InvalidOperationException($"The voyage reference requires a linear half-float target, got {linear.GetFormat()}.");
        linear.Convert(Image.Format.Rgbah);
        File.WriteAllBytes(ProjectSettings.GlobalizePath(ReplayOutputPath($"{label}.rgba16f")), linear.GetData());
        using var srgb = SdrReferenceCapture.EncodeFloatTarget(linear);
        var result = srgb.SavePng(ReplayOutputPath($"{label}.png"));
        if (result != Error.Ok) throw new IOException($"Cannot write voyage reference {label}: {result}.");
    }

    private async Task WaitForHomePier(Vector2 harbour)
    {
        bool wall = HasOption("cloud-wall") || HasOption("sea-visibility"), extended = false;
        long stallStarted = Stopwatch.GetTimestamp();
        var previous = _streaming.Metrics;
        while (true)
        {
            long now = Stopwatch.GetTimestamp();
            ulong frames = Engine.GetPhysicsFrames() - _sceneLoadPhysics;
            double total = Stopwatch.GetElapsedTime(_sceneLoadStarted, now).TotalSeconds;
            var sectors = _streaming.Metrics;
            if (wall && total >= ColdReadingHardLimitSeconds) throw PierTimeout(harbour, total, frames, sectors);
            if (_streaming.RequiredReady(harbour))
            {
                if (wall) Report($"Home pier ready: {total:F2} wall seconds from scene load, {frames} physics frames, cold read grace={extended}.");
                return;
            }
            if (extended && HarbourStreamAdvanced(previous, sectors)) stallStarted = now;
            if (Stopwatch.GetElapsedTime(stallStarted, now).TotalSeconds >= HarbourPreparationTimeoutSeconds)
            {
                if (!wall || frames >= MinimumStartupPhysicsFrames || sectors.Reading == 0)
                    throw PierTimeout(harbour, total, frames, sectors);
                if (!extended) Report($"Home pier still cold: {total:F2} wall seconds, {frames} physics frames, {sectors.Reading} sector reads.");
                extended = true;
            }
            previous = sectors;
            await NextFrame();
        }
    }

    private static bool HarbourStreamAdvanced(VoyageStreamingMetrics previous, VoyageStreamingMetrics current) =>
        current.Reading < previous.Reading || current.Prepared > previous.Prepared || current.Installed > previous.Installed;

    private TimeoutException PierTimeout(Vector2 harbour, double seconds, ulong frames, VoyageStreamingMetrics sectors) =>
        new($"Home pier did not load. {_streaming.BlockedReason(harbour)} Wall seconds from scene load: {seconds:F2}, " +
            $"physics frames: {frames}, sectors: {sectors}.");
}
