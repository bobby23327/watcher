using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const float DistantWallMeters = 8000f;
    private const float MatureAgeSeconds = 90f;
    private const int StudySettleFrames = 12;
    private static bool IsWallStudy { get; } = HasOption("cloud-wall") && HasOption("wall-study");

    private void StartBeforeMaturity(float targetMeters) =>
        WallWeather.StartCloudWall(targetMeters + WallSpeed * MatureAgeSeconds, WallSpeed, BudgetReplaySeed);

    private void RestoreMatureWall(float targetMeters, Vector3 point)
    {
        var saved = WallWeather.CaptureCloudWall() ?? throw new InvalidOperationException("The wall must be active.");
        // Seek between timed windows through the regular voyage restore. Keep the requested front position at age 90.
        double advance = (MatureAgeSeconds - saved.AgeSeconds) * saved.SpeedMetersPerSecond;
        double plane = saved.InitialPlaneMeters + WallWeather.CloudWallDistanceAt(point) - targetMeters - advance;
        WallWeather.RestoreCloudWall(saved with { InitialPlaneMeters = plane, AgeSeconds = MatureAgeSeconds });
        if (Mathf.Abs(WallWeather.CloudWallDistanceAt(point) - targetMeters) > 0.1f)
            throw new InvalidOperationException("The mature front was not restored at the requested location.");
    }

    private async Task RunWallStudy()
    {
        if (Math.Abs(_game.GetProcessDeltaTime() - 1d / MotionFps) > 0.00001d)
            throw new ArgumentException("Pass --fixed-fps 60 before -- when capturing the wall study.");
        string[] selectors = ["onset-only", "rim-only", "mist-only", "lightning-only"];
        string selected = selectors.Where(HasOption).SingleOrDefault();
        string folder = WallImageFolder("refinement");
        using var table = new StreamWriter(Path.Combine(folder, (selected ?? "all") + ".csv"));
        table.WriteLine("group,frame,age_s,shader_strength,eye_distance_m,flash,eye_x,eye_y,eye_z,look_x,look_y,look_z");
        double previousRate = _game.Station.Clock.RateMultiplier;
        try
        {
            SetWallClockRate(0);
            if (selected is null or "onset-only") await StudyOnset(table);
            if (selected is null or "rim-only") await StudyRim(table);
            if (selected is null or "mist-only") await StudyMist(table);
            if (selected == "lightning-only") await StudyDischarges(table);
        }
        finally { SetWallClockRate(previousRate); }
    }

    private async Task StudyDischarges(StreamWriter table)
    {
        var beacon = _game.Station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        float rpm = beacon.RotationsPerMinute;
        beacon.RotationsPerMinute = 0f;
        try
        {
            await StudyDischarge(table, false);
            await StudyDischarge(table, true);
        }
        finally { beacon.RotationsPerMinute = rpm; }
    }

    private async Task StudyDischarge(StreamWriter table, bool nearby)
    {
        StageWallPanorama();
        RestartWallAt(nearby ? InsideMeters : -900f);
        string group = nearby ? "lightning-near" : "lightning";
        var strike = await WaitForCloudPulse(nearby);
        var target = strike.Cloud.Lerp(strike.End, 0.40f);
        var eye = _wallCamera.GlobalPosition;
        target.Y = Mathf.Lerp(eye.Y, target.Y, 0.75f);
        LookFrom(eye, target);
        await StudyFrame(table, group, "onset");
        await RecordDischarge(strike, group);
        await StudyFrame(table, group, "after");
    }

    private async Task<LightningStrike> WaitForCloudPulse(bool nearby)
    {
        SetWallClockRate(20);
        long start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start).TotalMinutes < 3)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var eventState = WallWeather.Discharges;
            var strike = eventState.Strike;
            if (!eventState.HasActiveStrike || strike.ReachesSea || eventState.ReturnAge > -0.06f) continue;
            var delta = strike.Cloud - _wallCamera.GlobalPosition;
            if (nearby && (delta.Y > 1150f || new Vector2(delta.X, delta.Z).Length() > 1550f)) continue;
            SetWallClockRate(0);
            return strike;
        }
        throw new TimeoutException("No matching natural cloud discharge reached this viewpoint.");
    }

    private async Task RecordDischarge(LightningStrike strike, string group)
    {
        string folder = WallImageFolder(Path.Combine("refinement", group, "motion"));
        using var csv = new StreamWriter(Path.Combine(folder, "frames.csv"));
        csv.WriteLine("frame,elapsed_s,cloud_energy,source_x,source_y,source_z");
        double start = _game.Station.Clock.PlaybackSeconds;
        float peak = 0f;
        SetWallClockRate(1);
        for (int frame = 0; frame <= 39; frame++)
        {
            if (frame > 0)
                for (int i = 0; i < 2; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            double elapsed = _game.Station.Clock.PlaybackSeconds - start;
            if (Math.Abs(elapsed - frame / 30d) > 0.002d) throw new InvalidOperationException("The flash capture lost its 1× cadence.");
            var pulse = WallWeather.Discharges.Pulse;
            var p = strike.Cloud.Lerp(strike.End, pulse.CloudTravel);
            SaveMotionFrame(Path.Combine(folder, $"frame-{frame:D3}.png"));
            csv.WriteLine(FormattableString.Invariant($"{frame},{elapsed:F6},{pulse.Cloud:F5},{p.X:F2},{p.Y:F2},{p.Z:F2}"));
            peak = Mathf.Max(peak, pulse.Cloud);
        }
        SetWallClockRate(0);
        if (peak < 0.35f || WallWeather.Discharges.HasActiveStrike) throw new InvalidOperationException("The flash clip missed its peak or extinction.");
    }

    private async Task StudyOnset(StreamWriter table)
    {
        StageWallPanorama();
        await StudyFrame(table, "onset", "before");
        // Explicit 8 km also gives the earlier 6 km-default release exactly the same starting geometry.
        WallWeather.StartCloudWall(DistantWallMeters, WallSpeed, BudgetReplaySeed);
        double birth = _game.Station.Clock.PlaybackSeconds;
        await StudyFrame(table, "onset", "age-000");
        foreach (double age in new[] { 1d, 22.5d, 45d, 90d })
        {
            await AdvanceStudyClock(birth + age);
            await StudyFrame(table, "onset", FormattableString.Invariant($"age-{age:000.#}"));
        }
    }

    private async Task StudyRim(StreamWriter table)
    {
        WallWeather.ClearCloudWall();
        StageOffshoreView(ShelfEye, PanoramaTarget);
        var eye = _wallCamera.GlobalPosition;
        var oblique = new Vector3(-0.71f, 1.28f, -0.70f).Normalized();
        var grazing = new Vector3(-0.98f, 1.12f, -0.18f).Normalized();
        LookFrom(eye, eye + oblique);
        await StudyFrame(table, "rim", "oblique-clear");
        LookFrom(eye, eye + grazing);
        await StudyFrame(table, "rim", "grazing-clear");
        const float distanceToEye = 175f;
        StartBeforeMaturity(distanceToEye);
        RestoreMatureWall(distanceToEye, eye);
        LookFrom(eye, eye + oblique);
        await StudyFrame(table, "rim", "oblique-wall");
        LookFrom(eye, eye + grazing);
        await StudyFrame(table, "rim", "grazing-wall");
        WallWeather.ClearCloudWall();
        var splitSky = Vector3.Forward.Rotated(Vector3.Right, Mathf.DegToRad(46f)).Rotated(Vector3.Up, Mathf.DegToRad(95f));
        LookFrom(eye, eye + splitSky);
        await StudyFrame(table, "rim", "split-clear");
        const float splitDistanceMeters = 600f;
        StartBeforeMaturity(splitDistanceMeters);
        RestoreMatureWall(splitDistanceMeters, eye);
        await StudyFrame(table, "rim", "split-wall");
    }

    private async Task AdvanceStudyClock(double targetSeconds)
    {
        var clock = _game.Station.Clock;
        long started = Stopwatch.GetTimestamp();
        while (targetSeconds - clock.PlaybackSeconds > 0.00001d)
        {
            if (Stopwatch.GetElapsedTime(started).TotalMinutes > 2)
                throw new TimeoutException("The fixed-step wall study clock stalled.");
            SetWallClockRate(Math.Min(IslandClock.MaxRate, (targetSeconds - clock.PlaybackSeconds) * MotionFps));
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        SetWallClockRate(0);
        if (Math.Abs(clock.PlaybackSeconds - targetSeconds) > 0.002d)
            throw new InvalidOperationException("The capture passed the specified environment time.");
    }

    private async Task StudyFrame(StreamWriter table, string group, string label, Action<Image> inspect = null)
    {
        for (int i = 0; i < StudySettleFrames; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(Root);
        WriteWallImage(image, label, Path.Combine("refinement", group));
        inspect?.Invoke(image);
        var pose = _wallCamera.GlobalTransform;
        var eye = pose.Origin;
        var look = -pose.Basis.Z;
        using var wall = WallWeather.Atmosphere.Clouds.GetShaderParameter("cloud_wall_front");
        var age = WallWeather.CaptureCloudWall()?.AgeSeconds;
        float? distance = WallWeather.CloudWallActive ? WallWeather.CloudWallDistanceAt(eye) : null;
        table.WriteLine(FormattableString.Invariant($"{group},{label},{age:F3},{wall.AsVector4().W:F5},{distance:F2},{FlashStrength():F5},{eye.X:F4},{eye.Y:F4},{eye.Z:F4},{look.X:F5},{look.Y:F5},{look.Z:F5}"));
    }
}
