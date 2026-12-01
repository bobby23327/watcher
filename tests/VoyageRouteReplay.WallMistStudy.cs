using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const int MistPixelStride = 4;
    private const int MistMotionFrames = 31;
    private const int MistMotionStride = 6;
    private static readonly Vector2 MistBoatPosition = new(35, 160);

    private async Task TimeFirstMistEntry()
    {
        var mist = WallWeather.GetNodeOrNull<FogVolume>("CloudWallSeaMist")
            ?? throw new InvalidOperationException("The mist timing run requires the installed CloudWallSeaMist volume.");
        if (mist.IsVisibleInTree()) throw new InvalidOperationException("The offshore approach already submitted its local mist.");
        var eye = _wallCamera.GlobalPosition;
        // The front advances into the unchanged camera at its ordinary 8 m/s, independent of the measured frame rate.
        RestoreMatureWall(270f, eye);
        if (mist.IsVisibleInTree()) throw new InvalidOperationException("The first-mist approach must start outside the fog volume.");
        int leading = await WaitForFirstMist(mist);
        float entryDistance = WallWeather.CloudWallDistanceAt(eye);
        _streamPeakMs = _streaming.Metrics.MainThreadMillis;
        _peakVideoMib = Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / BytesPerMib;
        _peakProcessMib = System.Environment.WorkingSet / BytesPerMib;
        for (int i = 1; i < FirstDrawFrames; i++)
        {
            await NextFrame();
            RecordFrame();
        }
        _frameMs.RemoveRange(0, leading);
        _gpuMs.RemoveRange(0, leading);
        _renderCpuMs.RemoveRange(0, leading);
        _audit?.DiscardInitialFrames(leading);
        PrintLeg("wall_first_mist", (float)(_frameMs.Sum() / 1000d));
        Report($"wall_first_mist: volume first visible at eye distance {entryDistance:F2} m, followed for {FirstDrawFrames} frames.");
    }

    private async Task<int> WaitForFirstMist(FogVolume mist)
    {
        StartSampling();
        long start = Stopwatch.GetTimestamp();
        while (!mist.IsVisibleInTree())
        {
            if (Stopwatch.GetElapsedTime(start).TotalSeconds > 40d) throw new TimeoutException("The advancing local mist volume never entered the view.");
            // Keep the pre-entry audit bounded. The triggering frame and its complete CPU/GPU audit have already run when visibility is observed.
            if (_frameMs.Count >= ProbeSampleFrames - FirstDrawFrames) StartSampling();
            await NextFrame();
            RecordFrame();
        }
        return _frameMs.Count - 1;
    }

    private async Task ConfirmGrazingMist()
    {
        const float NearMistMeters = 95f;
        long start = Stopwatch.GetTimestamp();
        var eye = _game.Player.Lens;
        while (WallWeather.CloudWallDistanceAt(eye.GlobalPosition) > NearMistMeters)
        {
            if (Stopwatch.GetElapsedTime(start).TotalSeconds > 40d) throw new TimeoutException("The helm did not reach the near mist.");
            await NextFrame();
        }
        if (!WallWeather.GetNode<FogVolume>("CloudWallSeaMist").IsVisibleInTree())
            throw new InvalidOperationException("The real mist volume must remain visible aboard the approaching launch.");
        Report($"wall_near_mist: active at the helm, signed front distance={WallWeather.CloudWallDistanceAt(eye.GlobalPosition):F2} m.");
    }

    private async Task StudyMist(StreamWriter table)
    {
        WallWeather.ClearCloudWall();
        var beacon = _game.Station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        float savedRpm = beacon.RotationsPerMinute;
        bool frozen = Boat.Freeze, physics = Runtime.IsPhysicsProcessing(), lamp = Boat.Panel.Searchlight.Visible;
        try
        {
            beacon.RotationsPerMinute = 0f;
            var region = StageMistBoat(beacon);
            SetStudyLamp(true);
            await StudyFrame(table, "mist", "daylight");
            RestartWallAt(InsideMeters);
            await AdvanceStudyClock(_game.Station.Clock.PlaybackSeconds + 4d);
            await CaptureMistPairs(table, region);
            if (HasOption("mist-motion")) await CaptureMistMotion();
            await CaptureMistFlash(table);
        }
        finally
        {
            SetStudyLamp(lamp);
            beacon.RotationsPerMinute = savedRpm;
            Boat.Freeze = frozen;
            Runtime.SetPhysicsProcess(physics);
        }
    }

    private Rect2I StageMistBoat(LighthouseBeacon beacon)
    {
        var beaconXZ = new Vector2(beacon.GlobalPosition.X, beacon.GlobalPosition.Z) + Runtime.Origin;
        var seaward = MistBoatPosition + (MistBoatPosition - beaconXZ);
        SetWallHelm(MistBoatPosition, new Vector3(seaward.X, 0, seaward.Y));
        Runtime.SetPhysicsProcess(false);
        Boat.Freeze = true;
        var eye = Boat.ToGlobal(new Vector3(8, 0, -23));
        eye.Y = _game.Station.SeaHeightAt(new Vector2(eye.X, eye.Z)) + 1.8f;
        LookFrom(eye, Boat.ToGlobal(new Vector3(0, 3.3f, -7)));
        var lamp = Boat.Panel.Searchlight;
        var beamPoint = lamp.GlobalPosition - lamp.GlobalBasis.Z * 13f + Vector3.Up * 0.45f;
        var center = (Vector2I)_wallCamera.UnprojectPosition(beamPoint).Round();
        var size = new Vector2I(192, 72);
        var region = new Rect2I(center - size / 2, size);
        if (_wallCamera.IsPositionBehind(beamPoint) || !new Rect2I(Vector2I.Zero, ReplayTargetSize).Encloses(region))
            throw new InvalidOperationException($"Airborne searchlight sample is not visible at {center}.");
        return region;
    }

    private void SetStudyLamp(bool enabled)
    {
        var lamp = Boat.Panel.Searchlight;
        if (lamp.Visible != enabled) Boat.Panel.Activate(HelmButton.Searchlight);
        if (lamp.IsVisibleInTree() != enabled) throw new InvalidOperationException("The helm did not switch its real searchlight.");
    }

    private async Task CaptureMistPairs(StreamWriter table, Rect2I region)
    {
        string folder = WallImageFolder(Path.Combine("refinement", "mist"));
        using var output = new StreamWriter(Path.Combine(folder, "beam-response.csv"));
        output.WriteLine("elapsed_s,roi_x,roi_y,roi_width,roi_height,mean_lit_minus_unlit,mean_absolute_change_from_first");
        double start = _game.Station.Clock.PlaybackSeconds;
        float[] first = null;
        foreach (double elapsed in new[] { 0d, 1.5d, 3d })
        {
            await AdvanceStudyClock(start + elapsed);
            var response = await CaptureMistResponse(table, region, elapsed);
            first ??= response;
            float difference = response.Zip(first, (a, b) => Mathf.Abs(a - b)).Average();
            output.WriteLine(FormattableString.Invariant($"{elapsed:F2},{region.Position.X},{region.Position.Y},{region.Size.X},{region.Size.Y},{response.Average():F6},{difference:F6}"));
        }
    }

    private async Task<float[]> CaptureMistResponse(StreamWriter table, Rect2I region, double elapsed)
    {
        var response = new float[region.Area / (MistPixelStride * MistPixelStride)];
        string stem = FormattableString.Invariant($"time-{elapsed:0.0}");
        SetStudyLamp(false);
        await StudyFrame(table, "mist", stem + "-off", image => AccumulateMistLuma(image, region, response, -1f));
        SetStudyLamp(true);
        await StudyFrame(table, "mist", stem + "-on", image => AccumulateMistLuma(image, region, response, 1f));
        return response;
    }

    private static void AccumulateMistLuma(Image image, Rect2I region, float[] response, float sign)
    {
        int i = 0;
        for (int y = region.Position.Y; y < region.End.Y; y += MistPixelStride)
            for (int x = region.Position.X; x < region.End.X; x += MistPixelStride)
                response[i++] += sign * image.GetPixel(x, y).Luminance;
    }

    private async Task CaptureMistMotion()
    {
        if (!Boat.Freeze || !Boat.Panel.Searchlight.IsVisibleInTree())
            throw new InvalidOperationException("The mist movie needs a fixed launch and its working searchlight.");
        string folder = WallImageFolder(Path.Combine("refinement", "mist", "motion"));
        var clock = _game.Station.Clock;
        double savedRate = clock.RateMultiplier;
        SetWallClockRate(IslandClock.StandardRate);
        try { await WriteMistMotion(folder, clock); }
        finally { SetWallClockRate(savedRate); }
        Report($"Real-time searchlight mist: {MistMotionFrames} frames, {MotionFps / MistMotionStride} images/s, 768x432. {folder}");
    }

    private async Task WriteMistMotion(string folder, IslandClock clock)
    {
        using var csv = new StreamWriter(Path.Combine(folder, "frames.csv"));
        csv.WriteLine("frame,simulation_fps,environment_rate,environment_s,elapsed_s,wall_age_s,lightning");
        var pose = _wallCamera.GlobalTransform;
        var lamp = Boat.Panel.Searchlight;
        var lightPose = lamp.GlobalTransform;
        double start = clock.PlaybackSeconds;
        for (int index = 0; index < MistMotionFrames; index++)
        {
            if (index > 0)
                for (int step = 0; step < MistMotionStride; step++)
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            double instant = clock.PlaybackSeconds;
            double elapsed = instant - start;
            if (Math.Abs(elapsed - index * MistMotionStride / (double)MotionFps) > 0.002d || !_wallCamera.GlobalTransform.IsEqualApprox(pose))
                throw new InvalidOperationException($"The fixed-camera mist sequence lost its cadence at frame {index}.");
            if (!lamp.IsVisibleInTree() || !lamp.GlobalTransform.IsEqualApprox(lightPose))
                throw new InvalidOperationException($"The searchlight pose changed during mist frame {index}.");
            SaveMotionFrame(Path.Combine(folder, $"frame-{index:D3}.png"));
            csv.WriteLine(FormattableString.Invariant($"{index},{MotionFps},{clock.RateMultiplier},{instant:F6},{elapsed:F6},{WallWeather.CaptureCloudWall().AgeSeconds:F6},{FlashStrength():F6}"));
        }
    }

    private async Task CaptureMistFlash(StreamWriter table)
    {
        int serial = 0;
        void Fired(Vector3 point, int number) => serial = number;
        WallWeather.LightningDischarged += Fired;
        long started = Stopwatch.GetTimestamp();
        try
        {
            SetWallClockRate(8d);
            while (serial == 0 || FlashStrength() < VisibleCloudFlash)
            {
                if (Stopwatch.GetElapsedTime(started).TotalMinutes > 1)
                    throw new TimeoutException("No real cloud discharge reached the interior mist study.");
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            }
            SetWallClockRate(0);
            await StudyFrame(table, "mist", "cloud-discharge");
        }
        finally
        {
            SetWallClockRate(0);
            WallWeather.LightningDischarged -= Fired;
        }
    }
}
