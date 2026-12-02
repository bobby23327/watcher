using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const string PouchPassageLabel = "wall_pouch_passage";
    private const float PouchPassageStartMeters = 250f;
    private const float PouchPassageEndMeters = -600f;
    private const float PouchPassageMinimumTravelMeters = 50f;
    private const int PouchPassageFrameCapacity = 16384;
    private static readonly TimeSpan PouchPassageTimeout = TimeSpan.FromMinutes(3);
    private static readonly Vector2 PouchPassageStart = new(315f, -95f);
    private static readonly Vector2 PouchPassageTarget = new(1000f, -700f);

    private readonly record struct PouchPassageFrame(float DistanceMeters, Vector2 ChartPosition,
        float EyeHeightMeters, bool MistVisible, float RainMillimetersPerHour);

    private async Task MeasurePouchPassage()
    {
        if (!IsWallTiming || _audit == null || Engine.MaxFps != 0)
            throw new ArgumentException("Wall pouch passage requires uncapped wall-timing audit.");
        if (Root.GetTexture().GetSize() != ReplayTargetSize || Root.Msaa3D != Viewport.Msaa.Msaa2X ||
            Root.Scaling3DScale != 1f)
            throw new InvalidOperationException("Wall pouch passage needs native 1080p and 2x MSAA.");

        SetWallHelm(PouchPassageStart, new Vector3(PouchPassageTarget.X, 10f, PouchPassageTarget.Y));
        var lens = _game.Player.Lens;
        lens.MakeCurrent();
        SetStudyLamp(true);
        await WaitWallFrames(ProbeWarmupFrames);
        var departure = BoatPoint();
        Boat.Release();
        var route = new PouchPassageFrame[PouchPassageFrameCapacity];
        try
        {
            StartBeforeMaturity(PouchPassageStartMeters);
            RestoreMatureWall(PouchPassageStartMeters, lens.GlobalPosition);
            var mist = WallWeather.GetNodeOrNull<FogVolume>("CloudWallSeaMist")
                ?? throw new InvalidOperationException("The mature wall did not install its sea-mist volume.");
            int frames = await SamplePouchPassage(lens, mist, route);
            if (BoatPoint().DistanceTo(departure) < PouchPassageMinimumTravelMeters || !mist.IsVisibleInTree())
                throw new InvalidOperationException("The launch did not sail through the active mist.");
            WritePouchPassage(route.AsSpan(0, frames));
        }
        finally { DriveInput(Vector2.Zero); }
    }

    private async Task<int> SamplePouchPassage(Camera3D lens, FogVolume mist, PouchPassageFrame[] route)
    {
        Report($"wall_pouch_passage: starting at {BoatPoint()}, clock rate={_game.Station.Clock.RateMultiplier}, Release={!OS.IsDebugBuild()}.");
        StartSampling();
        long start = Stopwatch.GetTimestamp();
        for (int index = 0; index < route.Length; index++)
        {
            if (Stopwatch.GetElapsedTime(start) > PouchPassageTimeout)
                throw new TimeoutException($"The launch did not cross the wall from {PouchPassageStartMeters} to {PouchPassageEndMeters} m.");
            DriveInput(ControlToward(PouchPassageTarget, OpenSeaArrival));
            await NextFrame();
            RecordFrame();
            var eye = lens.GlobalPosition;
            float distance = WallWeather.CloudWallDistanceAt(eye);
            route[index] = new(distance, BoatPoint(), eye.Y, mist.IsVisibleInTree(), WallWeather.RainRateAt(eye));
            if (distance > PouchPassageEndMeters) continue;
            PrintLeg(PouchPassageLabel, (float)Stopwatch.GetElapsedTime(start).TotalSeconds, "wall-seconds");
            return index + 1;
        }
        throw new InvalidOperationException($"Wall pouch passage exceeded {route.Length} captured frames.");
    }

    private static void WritePouchPassage(ReadOnlySpan<PouchPassageFrame> frames)
    {
        var path = ProjectSettings.GlobalizePath(ReplayOutputPath("voyage-wall-pouch-passage.csv"));
        using var writer = new StreamWriter(path);
        writer.WriteLine("frame,front_distance_m,chart_x_m,chart_z_m,eye_y_m,mist_visible,rain_mm_per_hour");
        for (int index = 0; index < frames.Length; index++)
        {
            var frame = frames[index];
            writer.WriteLine(FormattableString.Invariant(
                $"{index},{frame.DistanceMeters:F3},{frame.ChartPosition.X:F3},{frame.ChartPosition.Y:F3},{frame.EyeHeightMeters:F3},{(frame.MistVisible ? 1 : 0)},{frame.RainMillimetersPerHour:F3}"));
        }
    }
}
