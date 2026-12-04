using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const float WallSpeed = 8f;
    private const float ApproachMeters = 2200f;
    private const float InsideMeters = -3200f;
    private const int FirstDrawFrames = 12;
    private const float VisibleCloudFlash = 0.12f;
    private const float CellLifetime = 300f;
    private static readonly Vector2 PanoramaPosition = new(92, 475);
    private static readonly Vector3 PanoramaTarget = new(-105, 76, -30);
    private Camera3D _wallCamera;
    private Weather WallWeather => _game.Station.Ocean;
    private readonly record struct WallBaseline(float Sky, Vector2 Sea);
    private static bool IsWallTiming { get; } = HasOption("cloud-wall") && HasOption("wall-timing");
    private static bool MeasuresFrameTimes { get; } = !HasOption("cloud-wall") || IsWallTiming;

    private async Task RunCloudWallReplay()
    {
        ValidateWallReplayOptions();
        Root.HdrOutputRequested = false;
        await PrepareHelm();
        if (!IsWallTiming) Runtime.GetNode<CanvasLayer>("VoyagePrompts").Hide();
        var captureHour = IsWallStudy && HasOption("night") ? new TimeOnly(22, 0) : new TimeOnly(14, 0);
        using var daylight = _game.Station.Clock.BeginStoryTimeHold(captureHour);
        await SetWallCourseWind();
        if (HasOption("wall-pouch-passage"))
        {
            await MeasurePouchPassage();
            return;
        }
        _wallCamera = (Camera3D)_game.Player.Lens.Duplicate();
        _game.AddChild(_wallCamera);
        if (IsWallStudy || IsWallMotion)
        {
            if (IsWallStudy) await RunWallStudy();
            else await RecordShelfMotion();
            return;
        }
        var baseline = await RunCloudWallRoute();
        if (baseline is { } visual && HasOption("wall-day"))
        {
            daylight.Cancel();
            await CheckNextWallDay(visual.Sky);
        }
    }

    private void ValidateWallReplayOptions()
    {
        if (!_profileViewport.IsValid || RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The cloud wall replay needs a Forward+ display.");
        if (IsWallTiming && (IsWallMotion || HasOption("wall-day")))
            throw new ArgumentException("Use wall-timing separately from wall-motion and wall-day.");
        if (IsWallStudy && (IsWallTiming || IsWallMotion || HasOption("wall-day")))
            throw new ArgumentException("Run wall-study in its own fixed-step process.");
    }

    private async Task<WallBaseline?> RunCloudWallRoute()
    {
        StageWallPanorama();
        await WallSteadyView("wall_clear");
        WallBaseline? baseline = null;
        if (!IsWallTiming) baseline = new(CaptureWallView("clear"), await CaptureSeaSides("clear-sea"));
        await WaitWallFrames(ProbeWarmupFrames);
        await ActivateWall();
        await WallSteadyView("wall_approach", "approach");
        if (baseline is { } visual) VerifySeaSides(visual.Sea, await CaptureSeaSides("split-sea"));
        await MeasureWallCells();
        if (IsWallTiming)
        {
            await TimeFirstMistEntry();
            RestartWallAt(ShelfApproachMeters);
        }
        else await CaptureShelfStill();
        await MeasureGrazingWall();
        await MeasureWallInterior(baseline);
        return baseline;
    }

    private async Task SetWallCourseWind()
    {
        var breeze = (WeatherProcess)GD.Load<WeatherProcess>("res://world/weather/processes/sea_breeze.tres").Duplicate(true);
        breeze.Stages[0].Air = new WeatherProfile { WindFromDegrees = 0, WindSpeed = HorizontalWind.FairSpeed };
        breeze.Stages[0].DurationSeconds = 3600;
        WallWeather.PlayProcess(breeze, BudgetReplaySeed);
        long start = Stopwatch.GetTimestamp();
        while (WallWeather.Conditions.Heading.Dot(Vector2.Down) < 0.99999f)
        {
            if (Stopwatch.GetElapsedTime(start).TotalSeconds > 30)
                throw new TimeoutException("The survey sea-breeze bearing did not settle.");
            await NextFrame();
        }
    }

    private void StageWallPanorama()
    {
        StageOffshoreView(PanoramaPosition, PanoramaTarget, 12f);
    }

    private void StageOffshoreView(Vector2 chartPosition, Vector3 chartTarget, float eastOffset = 0f)
    {
        SetWallHelm(chartPosition, chartTarget);
        var point = chartPosition - Runtime.Origin;
        var target = chartTarget - new Vector3(Runtime.Origin.X, 0, Runtime.Origin.Y);
        var eye = new Vector3(point.X + eastOffset, _game.Station.SeaHeightAt(point) + 6.5f, point.Y);
        LookFrom(eye, target);
    }

    private void LookFrom(Vector3 eye, Vector3 target)
    {
        _wallCamera.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        _wallCamera.LookAtFromPosition(eye, target);
        _wallCamera.ResetPhysicsInterpolation();
        _wallCamera.MakeCurrent();
    }

    private void SetWallHelm(Vector2 chartPosition, Vector3 chartTarget)
    {
        var local = chartPosition - Runtime.Origin;
        float yaw = Mathf.Atan2(chartPosition.X - chartTarget.X, chartPosition.Y - chartTarget.Z);
        Boat.Tie(new(local.X, _game.Station.SeaHeightAt(local), local.Y), yaw);
        _game.Player.TakeHelm(Boat.Seat, yaw, 0.085f);
    }

    private async Task ActivateWall()
    {
        await SampleWallFrames("wall_first_draw", FirstDrawFrames, () => StartBeforeMaturity(ApproachMeters));
        RestoreMatureWall(ApproachMeters, WallWeather.GlobalPosition);
    }

    private async Task MeasureWallCells()
    {
        var origin = Runtime.Origin;
        using var near = WallWeather.SpawnStormCell(WeatherCellKind.Thundershower, new Vector2(-470, -940) - origin,
            CellLifetime, BudgetReplaySeed + 1, StormCellStart.Mature);
        using (WallWeather.SpawnStormCell(WeatherCellKind.Thundershower, new Vector2(1050, -1400) - origin,
            CellLifetime, BudgetReplaySeed + 2, StormCellStart.Mature))
        {
            await WallSteadyView("wall_two_showers", "two-showers");
        }
        using var deep = WallWeather.SpawnStormCell(WeatherCellKind.Supercell, new Vector2(2700, -4100) - origin,
            CellLifetime, BudgetReplaySeed + 3, StormCellStart.Mature);
        await WallSteadyView("wall_mixed_cells", "mixed-cells");
    }

    private async Task MeasureGrazingWall()
    {
        SetWallHelm(new(315, -95), new(1000, 10, -145));
        _game.Player.Lens.MakeCurrent();
        Boat.Release();
        DriveInput(new(0, 0.68f));
        try
        {
            await WallSteadyView("wall_grazing_underway", "grazing-underway");
            if (IsWallTiming) await ConfirmGrazingMist();
        }
        finally { DriveInput(Vector2.Zero); }
    }

    private void RestartWallAt(float distance)
    {
        WallWeather.ClearCloudWall();
        if (distance <= 0f) WallWeather.StartCloudWall(distance, WallSpeed, BudgetReplaySeed);
        else
        {
            StartBeforeMaturity(distance);
            RestoreMatureWall(distance, WallWeather.GlobalPosition);
        }
    }

    private async Task MeasureWallInterior(WallBaseline? baseline)
    {
        StageWallPanorama();
        RestartWallAt(InsideMeters);
        await MeasureCloudFlash();
        await WallSteadyView("wall_interior");
        if (baseline is not { } visual) return;
        await WaitForQuietCloud();
        float coveredSky = CaptureWallView("interior");
        Report($"Matched panorama sky mean (SDR luma): clear={visual.Sky:F3}, covered={coveredSky:F3}.");
        if (visual.Sky <= 0f || coveredSky > visual.Sky * 0.55f)
            throw new InvalidOperationException("The covered daylight sky must be visibly darker than the matched clear panorama.");
    }

    private async Task MeasureCloudFlash()
    {
        int serial = 0;
        void Discharge(Vector3 world, int number) => serial = number;
        WallWeather.LightningDischarged += Discharge;
        double peakMs = 0d;
        long start = Stopwatch.GetTimestamp(), last = start;
        try
        {
            while (Stopwatch.GetElapsedTime(start).TotalSeconds < 120d)
            {
                await NextFrame();
                long now = Stopwatch.GetTimestamp();
                if (IsWallTiming && serial > 0) peakMs = Math.Max(peakMs, Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
                if (serial == 0 || FlashStrength() < VisibleCloudFlash) continue;
                if (IsWallTiming) Report($"wall_first_flash serial={serial}, peak to first visible pulse={peakMs:F2} ms.");
                else CaptureWallView("interior-flash");
                return;
            }
            throw new TimeoutException("No visible discharge arrived inside the covered sea.");
        }
        finally { WallWeather.LightningDischarged -= Discharge; }
    }

    private async Task CheckNextWallDay(float clearSky)
    {
        var clock = _game.Station.Clock;
        if (clock.SetHour(14) != Error.Ok || clock.SetRateMultiplier(IslandClock.MaxRate) != Error.Ok)
            throw new InvalidOperationException("The long-running wall replay needs an accelerated daylight cycle.");
        double end = clock.PlaybackSeconds + IslandClock.DaySeconds;
        long started = Stopwatch.GetTimestamp();
        while (clock.PlaybackSeconds < end)
        {
            if (Stopwatch.GetElapsedTime(started).TotalMinutes > 4d) throw new TimeoutException("Wall daylight cycle stalled.");
            await NextFrame();
        }
        if (clock.SetRateMultiplier(1d) != Error.Ok) throw new InvalidOperationException("Cannot restore the patrol clock.");
        await WaitForQuietCloud();
        float nextDay = CaptureWallView("interior-next-day");
        if (!WallWeather.CloudWallActive || nextDay > clearSky * 0.55f)
            throw new InvalidOperationException("The wall must still cover the sky after a full simulated day.");
    }

    private float FlashStrength()
    {
        using var pulse = WallWeather.Atmosphere.Clouds.GetShaderParameter("lightning");
        return pulse.AsSingle();
    }

    private async Task WaitForQuietCloud()
    {
        long start = Stopwatch.GetTimestamp();
        int quietFrames = 0;
        while (quietFrames < 12)
        {
            if (Stopwatch.GetElapsedTime(start).TotalSeconds > 30d) throw new TimeoutException("No quiet wall interval.");
            await NextFrame();
            quietFrames = FlashStrength() > 0.01f ? 0 : quietFrames + 1;
        }
    }

    private async Task WallSteadyView(string label, string photo = null)
    {
        await WaitWallFrames(ProbeWarmupFrames);
        await SampleWallFrames(label, ProbeSampleFrames);
        if (!IsWallTiming && photo != null) CaptureWallView(photo);
    }

    private async Task WaitWallFrames(int frames)
    {
        for (int i = 0; i < frames; i++) await NextFrame();
    }

    private async Task SampleWallFrames(string label, int frames, Action activate = null)
    {
        if (!IsWallTiming)
        {
            activate?.Invoke();
            await WaitWallFrames(frames);
            return;
        }
        StartSampling();
        long start = Stopwatch.GetTimestamp();
        activate?.Invoke();
        for (int i = 0; i < frames; i++)
        {
            await NextFrame();
            RecordFrame();
        }
        PrintLeg(label, (float)Stopwatch.GetElapsedTime(start).TotalSeconds);
    }

    private float CaptureWallView(string label)
    {
        using var image = SdrReferenceCapture.Read(Root);
        WriteWallImage(image, label);
        image.Resize(48, 27, Image.Interpolation.Trilinear);
        float sky = 0f;
        for (int y = 1; y < 8; y++)
            for (int x = 0; x < image.GetWidth(); x++) sky += image.GetPixel(x, y).Luminance;
        return sky / (7 * image.GetWidth());
    }

    private void WriteWallImage(Image image, string label, string subdirectory = "")
    {
        if (image.GetSize() != ReplayTargetSize)
            throw new InvalidOperationException($"Expected native {ReplayTargetSize}, got {image.GetSize()}.");
        string folder = WallImageFolder(subdirectory);
        string path = Path.Combine(folder, label + ".png");
        if (image.SavePng(path) != Error.Ok) throw new IOException($"Cannot save cloud wall frame at {path}.");
        var eye = Root.GetCamera3D().GlobalPosition;
        string front = WallWeather.CloudWallActive ? $"{WallWeather.CloudWallDistanceAt(eye):F1} m" : "inactive";
        Report($"wall_image {path} eye={eye}, signed front distance={front}.");
    }

    private static string WallImageFolder(string subdirectory)
    {
        string folder = Path.Combine(ProjectSettings.GlobalizePath(ReplayOutputPath("cloud-wall-replay")), subdirectory);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private async Task<Vector2> CaptureSeaSides(string label)
    {
        var offset = new Vector3(Runtime.Origin.X, 0, Runtime.Origin.Y);
        // Both sea patches lie beyond the island's far shadow cascade and share a comparable path through the air.
        var sunlit = new Vector3(5070, 0, -1570) - offset;
        var covered = new Vector3(5070, 0, -2830) - offset;
        LookFrom(new Vector3(6100, 155, -2200) - offset, (sunlit + covered) * 0.5f);
        for (int i = 0; i < ProbeWarmupFrames; i++) await NextFrame();
        if (WallWeather.CloudWallActive && (WallWeather.CloudWallDistanceAt(sunlit) <= 0 || WallWeather.CloudWallDistanceAt(covered) >= 0))
            throw new InvalidOperationException("The two sea probes must straddle the active cloud front.");
        using var image = SdrReferenceCapture.Read(Root);
        WriteWallImage(image, label);
        var sides = new Vector2(SeaPatchMean(image, sunlit), SeaPatchMean(image, covered));
        StageWallPanorama();
        return sides;
    }

    private float SeaPatchMean(Image image, Vector3 point)
    {
        var center = (Vector2I)_wallCamera.UnprojectPosition(point);
        var patch = new Rect2I(center - new Vector2I(30, 5), new(60, 10));
        if (!new Rect2I(Vector2I.Zero, image.GetSize()).Encloses(patch))
            throw new InvalidOperationException("The sea patch fell outside the measured viewport.");
        float total = 0;
        for (int y = patch.Position.Y; y < patch.End.Y; y++)
            for (int x = patch.Position.X; x < patch.End.X; x++) total += image.GetPixel(x, y).Luminance;
        return total / patch.Area;
    }

    private static void VerifySeaSides(Vector2 clear, Vector2 advancing)
    {
        if (clear.X <= 0 || clear.Y <= 0) throw new InvalidOperationException("Both clear-water samples need daylight.");
        var retained = advancing / clear;
        Report($"Sea SDR luma ahead/behind: clear={clear}, approaching={advancing}, retained={retained}.");
        if (retained.X < 0.45f || retained.Y > retained.X - 0.08f)
            throw new InvalidOperationException("The remote water behind the wall must darken relative to water ahead.");
    }
}
