using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private static readonly Vector2 ShelfEye = new(280, 220);
    private const float ShelfApproachMeters = 170f;
    private const float ShelfPanMeters = 120f;
    private const float ShelfAimBelowBeaconMeters = 40f;
    private const int MotionFps = 60, MotionStride = 6, MotionFrames = 48;
    private const double MotionEnvironmentRate = 20d;
    private const double MotionIntervalSeconds = MotionEnvironmentRate * MotionStride / MotionFps;
    private static bool IsWallMotion { get; } = HasOption("cloud-wall") && HasOption("wall-motion");

    private async Task CaptureShelfStill()
    {
        await ApproachShelfCamera();
        using var image = SdrReferenceCapture.Read(Root);
        WriteWallImage(image, "shelf-over-tower", "shelf-still");
    }

    private async Task ApproachShelfCamera()
    {
        var lamp = _game.Station.RequireFixture<LighthouseBeacon>("lighthouse_beacon").GlobalPosition;
        var lampChart = lamp + new Vector3(Runtime.Origin.X, 0, Runtime.Origin.Y);
        var heading = new Vector3(lampChart.X - ShelfEye.X, 0, lampChart.Z - ShelfEye.Y).Normalized();
        var aim = lampChart - heading.Cross(Vector3.Up) * ShelfPanMeters - Vector3.Up * ShelfAimBelowBeaconMeters;
        StageOffshoreView(ShelfEye, aim);
        var clock = _game.Station.Clock;
        double previousRate = clock.RateMultiplier;
        SetWallClockRate(MotionEnvironmentRate);
        long start = Stopwatch.GetTimestamp();
        try
        {
            while (WallWeather.CloudWallDistanceAt(WallWeather.GlobalPosition) > ShelfApproachMeters)
            {
                if (Stopwatch.GetElapsedTime(start).TotalMinutes > 2d) throw new TimeoutException("Shelf approach stalled.");
                await NextFrame();
            }
        }
        finally { SetWallClockRate(previousRate); }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        float remaining = WallWeather.CloudWallDistanceAt(WallWeather.GlobalPosition);
        float beaconX = _wallCamera.UnprojectPosition(lamp).X / Root.Size.X;
        if (remaining is < 95f or > 205f || beaconX is < 0.53f or > 0.87f)
            throw new InvalidOperationException($"Unexpected shelf composition: tower x={beaconX:F3}, distance={remaining:F1} m.");
    }

    private void SetWallClockRate(double rate)
    {
        if (_game.Station.Clock.SetRateMultiplier(rate) != Error.Ok)
            throw new InvalidOperationException($"Cannot set the cloud wall replay to {rate}×.");
    }

    private async Task RecordShelfMotion()
    {
        if (Math.Abs(_game.GetProcessDeltaTime() - 1d / MotionFps) > 0.00001d)
            throw new ArgumentException("Start the motion capture with --fixed-fps 60 before the user arguments.");
        WallWeather.StartCloudWall(650f, WallSpeed, BudgetReplaySeed);
        await ApproachShelfCamera();
        string folder = WallImageFolder("shelf-motion");
        var clock = _game.Station.Clock;
        double previousRate = clock.RateMultiplier;
        SetWallClockRate(MotionEnvironmentRate);
        try
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            await CaptureMotionSequence(folder, clock.PlaybackSeconds);
        }
        finally { SetWallClockRate(previousRate); }
        Report($"Wall motion: {MotionFrames} frames at 768x432, {MotionFps} Hz, {MotionEnvironmentRate}×, " +
            $"{MotionIntervalSeconds} environment seconds per saved frame. {folder}");
    }

    private async Task CaptureMotionSequence(string folder, double startSeconds)
    {
        using var csv = new StreamWriter(Path.Combine(folder, "frames.csv"));
        csv.WriteLine("frame,simulation_fps,environment_rate,elapsed_environment_s,station_front_m,eye_front_m");
        for (int index = 0; index < MotionFrames; index++)
        {
            if (index > 0)
                for (int step = 0; step < MotionStride; step++)
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            double elapsed = _game.Station.Clock.PlaybackSeconds - startSeconds;
            if (Math.Abs(elapsed - index * MotionIntervalSeconds) > 0.002d)
                throw new InvalidOperationException($"Motion frame {index} fell outside the fixed simulation cadence ({elapsed:F3}s).");
            float stationDistance = WallWeather.CloudWallDistanceAt(WallWeather.GlobalPosition);
            float eyeDistance = WallWeather.CloudWallDistanceAt(_wallCamera.GlobalPosition);
            SaveMotionFrame(Path.Combine(folder, $"frame-{index:D3}.png"));
            csv.WriteLine(FormattableString.Invariant($"{index},{MotionFps},{MotionEnvironmentRate},{elapsed:F3},{stationDistance:F2},{eyeDistance:F2}"));
            if ((index == 0 && eyeDistance <= 0f) || (index == MotionFrames - 1 && eyeDistance >= 0f))
                throw new InvalidOperationException("The moving front must pass the motion-capture eye.");
        }
    }

    private void SaveMotionFrame(string path)
    {
        using var frame = SdrReferenceCapture.Read(Root);
        if (frame.GetSize() != ReplayTargetSize || !_game.Paint.PaintEnabled)
            throw new InvalidOperationException("The motion capture needs the native 1080p painted patrol view.");
        frame.Resize(768, 432, Image.Interpolation.Lanczos);
        if (frame.SavePng(path) != Error.Ok) throw new IOException($"Cannot save wall motion frame at {path}.");
    }
}
