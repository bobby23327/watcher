using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const float WallSpeed = 8f;
    private const float ApproachMeters = 2200f;
    private const float GrazingMeters = 160f;
    private const float InsideMeters = -3200f;
    private const int FirstDrawFrames = 12;
    private const float VisibleCloudFlash = 0.12f;
    private const float CellLifetime = 300f;
    private static readonly Vector2 PanoramaPosition = new(92, 475);
    private static readonly Vector3 PanoramaTarget = new(-105, 76, -30);
    private Camera3D _wallCamera;
    private Weather WallWeather => _game.Station.Ocean;

    private async Task RunCloudWallReplay()
    {
        if (!_profileViewport.IsValid || RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The cloud wall replay needs a Forward+ display.");
        Root.HdrOutputRequested = false;
        await PrepareHelm();
        using var daylight = _game.Station.Clock.BeginStoryTimeHold(new TimeOnly(14, 0));
        await SetWallCourseWind();
        _wallCamera = (Camera3D)_game.Player.Lens.Duplicate();
        _game.AddChild(_wallCamera);
        StageWallPanorama();
        await WallSteadyView("wall_clear");
        float clearSky = CaptureWallView("clear");
        var clearSea = await CaptureSeaSides("clear-sea");
        for (int i = 0; i < ProbeWarmupFrames; i++) await NextFrame();
        await ActivateWall();
        await WallSteadyView("wall_approach");
        CaptureWallView("approach");
        VerifySeaSides(clearSea, await CaptureSeaSides("split-sea"));
        await MeasureWallCells();
        await MeasureGrazingWall();
        await MeasureWallInterior(clearSky);
        if (HasOption("wall-day"))
        {
            daylight.Cancel();
            await CheckNextWallDay(clearSky);
        }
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
        SetWallHelm(PanoramaPosition, PanoramaTarget);
        var point = PanoramaPosition - Runtime.Origin;
        var target = PanoramaTarget - new Vector3(Runtime.Origin.X, 0, Runtime.Origin.Y);
        var eye = new Vector3(point.X + 12, _game.Station.SeaHeightAt(point) + 6.5f, point.Y);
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
        StartSampling();
        long started = Stopwatch.GetTimestamp();
        WallWeather.StartCloudWall(ApproachMeters, WallSpeed, BudgetReplaySeed);
        for (int i = 0; i < FirstDrawFrames; i++)
        {
            await NextFrame();
            RecordFrame();
        }
        PrintLeg("wall_first_draw", (float)Stopwatch.GetElapsedTime(started).TotalSeconds);
    }

    private async Task MeasureWallCells()
    {
        var origin = Runtime.Origin;
        using var near = WallWeather.SpawnStormCell(WeatherCellKind.Thundershower, new Vector2(-470, -940) - origin,
            CellLifetime, BudgetReplaySeed + 1);
        using (WallWeather.SpawnStormCell(WeatherCellKind.Thundershower, new Vector2(1050, -1400) - origin,
            CellLifetime, BudgetReplaySeed + 2))
        {
            await WallSteadyView("wall_two_showers");
            CaptureWallView("two-showers");
        }
        using var deep = WallWeather.SpawnStormCell(WeatherCellKind.Supercell, new Vector2(2700, -4100) - origin,
            CellLifetime, BudgetReplaySeed + 3);
        await WallSteadyView("wall_mixed_cells");
        CaptureWallView("mixed-cells");
    }

    private async Task MeasureGrazingWall()
    {
        WallWeather.ClearCloudWall();
        WallWeather.StartCloudWall(GrazingMeters, WallSpeed, BudgetReplaySeed);
        SetWallHelm(new(315, -95), new(1000, 10, -145));
        _game.Player.Lens.MakeCurrent();
        Boat.Release();
        DriveInput(new(0, 0.68f));
        try
        {
            await WallSteadyView("wall_grazing_underway");
            CaptureWallView("grazing-underway");
        }
        finally { DriveInput(Vector2.Zero); }
    }

    private async Task MeasureWallInterior(float clearSky)
    {
        WallWeather.ClearCloudWall();
        StageWallPanorama();
        WallWeather.StartCloudWall(InsideMeters, WallSpeed, BudgetReplaySeed);
        await MeasureCloudFlash();
        await WallSteadyView("wall_interior");
        await WaitForQuietCloud();
        float coveredSky = CaptureWallView("interior");
        Report($"Matched panorama sky mean (SDR luma): clear={clearSky:F3}, covered={coveredSky:F3}.");
        if (clearSky <= 0f || coveredSky > clearSky * 0.55f)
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
                if (serial > 0) peakMs = Math.Max(peakMs, Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
                if (serial == 0 || FlashStrength() < VisibleCloudFlash) continue;
                Report($"wall_first_flash serial={serial}, peak to first visible pulse={peakMs:F2} ms.");
                CaptureWallView("interior-flash");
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

    private async Task WallSteadyView(string label)
    {
        for (int i = 0; i < ProbeWarmupFrames; i++) await NextFrame();
        StartSampling();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < ProbeSampleFrames; i++)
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

    private void WriteWallImage(Image image, string label)
    {
        if (image.GetSize() != BudgetReplaySize)
            throw new InvalidOperationException($"Expected native {BudgetReplaySize}, got {image.GetSize()}.");
        string folder = ProjectSettings.GlobalizePath("user://cloud-wall-replay");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, label + ".png");
        if (image.SavePng(path) != Error.Ok) throw new IOException($"Cannot save cloud wall frame at {path}.");
        var eye = Root.GetCamera3D().GlobalPosition;
        string front = WallWeather.CloudWallActive ? $"{WallWeather.CloudWallDistanceAt(eye):F1} m" : "inactive";
        Report($"wall_image {path} eye={eye}, signed front distance={front}.");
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
