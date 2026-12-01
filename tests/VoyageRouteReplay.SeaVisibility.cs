using Godot;
using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const float VisibilityChartInsetMeters = 360f;
    private const float VisibilityTowerHeightMeters = 54f;
    private const float VisibilityTelescopeMagnification = 6f;
    private const int VisibilityCaptureSettleFrames = 24;
    private const float VisibilityExtinctionTolerance = 0.001f;
    private const float PlayerFarMeters = 2400f;
    private const float ClearRangeKm = 10f;
    private const float SquallRangeKm = 4f;
    private const float ExpectedNativeFogKm = 0.112f;
    private const float ReferenceContrast = 0.1f;
    private const float NearWaterEyeClearance = 0.65f;
    private const float NearWaterEyeLead = 12f;
    private const double VisibilityWeatherTimeoutSeconds = 60d;

    private async Task RunSeaVisibilityReplay()
    {
        if (!_profileViewport.IsValid) throw new NotSupportedException("Sea visibility replay requires Forward+.");
        Root.HdrOutputRequested = false;
        await PrepareHelm();
        using var daylight = _game.Station.Clock.BeginStoryTimeHold(new TimeOnly(HasOption("night") ? 22 : 14, 0));
        _wallCamera = (Camera3D)_game.Player.Lens.Duplicate();
        if (!Mathf.IsEqualApprox(_wallCamera.Far, PlayerFarMeters))
            throw new InvalidOperationException($"Expected the player far plane at {PlayerFarMeters} m, got {_wallCamera.Far} m.");
        _game.AddChild(_wallCamera);
        Runtime.GetNode<CanvasLayer>("VoyagePrompts").Hide();
        bool squall = HasOption("squall");
        await WaitForVisibilityWeather(squall ? SquallRangeKm : ClearRangeKm);
        await CaptureIslandVisibility(HasOption("night") ? "night" : squall ? "squall" : "clear");
        if (HasOption("night")) return;
        await CaptureSeaHorizon(squall);
    }

    private async Task CaptureSeaHorizon(bool squall)
    {
        var bounds = Runtime.Chart.Bounds;
        var edge = bounds.Grow(-VisibilityChartInsetMeters);
        var eye = new Vector2((edge.Position.X + edge.End.X) * 0.5f, edge.Position.Y);
        await TakeVisibilityPictures("station", ShelfEye, Vector2.Up, VisibilityTowerHeightMeters, 1f);
        await TakeVisibilityPictures("north", eye, Vector2.Up, 0f, 1f);
        await TakeVisibilityPictures("north-waterline", eye, Vector2.Up, 0f, 1f, NearWaterEyeClearance, NearWaterEyeLead);
        await TakeVisibilityPictures("north-telescope", eye, Vector2.Up, VisibilityTowerHeightMeters, VisibilityTelescopeMagnification);
        await TakeVisibilityPictures("corner", edge.Position, new Vector2(-1, -1).Normalized(), VisibilityTowerHeightMeters, 1f);
        await TakeVisibilityPictures("west", new Vector2(edge.Position.X, 0f), Vector2.Left, 0f, 1f);
        await TakeVisibilityPictures("east", new Vector2(edge.End.X, 0f), Vector2.Right, 0f, 1f);
        await TakeVisibilityPictures("south", new Vector2(0f, edge.End.Y), Vector2.Down, 0f, 1f);
        if (!squall) await CaptureSquallVisibility(eye);
    }

    private async Task CaptureIslandVisibility(string weather)
    {
        foreach (var coast in Runtime.Chart.Coasts.Where(coast => !string.IsNullOrEmpty(coast.Proxy)))
        {
            var heading = (coast.Center - ShelfEye).Normalized();
            await TakeVisibilityPictures($"{weather}-{coast.Id}-tower", ShelfEye, heading, VisibilityTowerHeightMeters, 1f);
            await TakeVisibilityPictures($"{weather}-{coast.Id}-helm", ShelfEye, heading, 0f, 1f);
        }
    }

    private async Task CaptureSquallVisibility(Vector2 north)
    {
        var result = _game.Station.SetWeatherPreset(WeatherPreset.Squall);
        if (result != Error.Ok) throw new InvalidOperationException($"Cannot start the visibility squall: {result}.");
        await WaitForVisibilityWeather(SquallRangeKm);
        await CaptureIslandVisibility("squall");
        await TakeVisibilityPictures("squall-north", north, Vector2.Up, 0f, 1f);
        await TakeVisibilityPictures("squall-north-telescope", north, Vector2.Up, VisibilityTowerHeightMeters,
            VisibilityTelescopeMagnification);
    }

    private async Task WaitForVisibilityWeather(float rangeKm)
    {
        var light = WallWeather.Atmosphere;
        float expected = -Mathf.Log(ReferenceContrast) / rangeKm;
        long started = Stopwatch.GetTimestamp();
        float extinction;
        do
        {
            await NextFrame();
            extinction = light.Clouds.GetShaderParameter("maritime_visibility_profile").AsVector4().W;
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > VisibilityWeatherTimeoutSeconds)
                throw new TimeoutException($"Visibility extinction {extinction:F3} did not settle to {expected:F3} km⁻¹.");
        } while (Mathf.Abs(extinction - expected) > VisibilityExtinctionTolerance);
        var effects = (_wallCamera.Compositor ?? light.Compositor).CompositorEffects;
        if (!effects.Any(effect => effect is MaritimeAerialPerspective { Enabled: true }))
            throw new InvalidOperationException("The actual voyage camera needs its opaque visibility pass.");
        bool sea = light.Clouds.GetShaderParameter("maritime_far_sea_enabled").AsBool();
        float nearKm = light.Clouds.GetShaderParameter("maritime_native_fog_km").AsSingle();
        if (!sea || light.Environment.FogEnabled || Mathf.Abs(nearKm - ExpectedNativeFogKm) > VisibilityExtinctionTolerance)
            throw new InvalidOperationException($"Voyage fog handoff mismatch: analytic {sea}, native {nearKm:F3} km.");
        Report($"Visibility contrast range {rangeKm:F0} km, extinction {extinction:F3} km⁻¹, native fog {nearKm:F3} km.");
    }

    private async Task TakeVisibilityPictures(string name, Vector2 chart, Vector2 heading, float height, float zoom,
        float eyeClearance = 4f, float forwardOffset = 0f)
    {
        var goal = chart + 100f * heading;
        SetWallHelm(chart, new Vector3(goal.X, 0f, goal.Y));
        for (int i = 0; i < VisibilityCaptureSettleFrames; i++) await NextFrame();
        var local = chart - Runtime.Origin + forwardOffset * heading;
        var eye = new Vector3(local.X, _game.Station.SeaHeightAt(local) + height + eyeClearance, local.Y);
        var fov = Mathf.DegToRad(_game.Player.Lens.Fov) * 0.5f;
        _wallCamera.Fov = Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(fov) / zoom));
        LookFrom(eye, eye + new Vector3(heading.X, -0.016f, heading.Y));
        for (int i = 0; i < VisibilityCaptureSettleFrames; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (_audit != null) await SampleVisibility(name);
        using var image = SdrReferenceCapture.Read(Root);
        var directory = ReplayOutputPath("sea-visibility");
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(directory));
        var path = Path.Combine(directory, $"{name}.png");
        var error = image.SavePng(path);
        if (error != Error.Ok) throw new IOException($"Cannot capture {path}: {error}.");
        Report($"Sea visibility {name} eye={eye}, origin={Runtime.Origin}, fov={_wallCamera.Fov:F2}, clip={_wallCamera.Far:F0} m.");
    }

    private async Task SampleVisibility(string name)
    {
        long start = Stopwatch.GetTimestamp();
        StartSampling();
        for (int frame = 0; frame < ProbeSampleFrames; frame++)
        {
            await NextFrame();
            RecordFrame();
        }
        PrintLeg("visibility_" + name, (float)Stopwatch.GetElapsedTime(start).TotalSeconds, "wall-seconds");
    }
}
