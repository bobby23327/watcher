using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Watcher.Domain.Weather;

public partial class RegionalClimateTest : AsyncSceneTest
{
    private const string WeatherScenePath = "res://world/weather/weather.tscn";
    private const string SeaBreezePath = "res://world/weather/processes/sea_breeze.tres";
    private const string EvacuationProcessPath = "res://world/weather/processes/evacuation_superstorm.tres";
    private const double GameHourSeconds = IslandClock.DaySeconds / 24.0;
    private const int DailySampleHours = 3;
    private const int GameplayStormSlots = 4;
    private const float MinimumPrevailingTurnDegrees = 5f;
    private const float BlendSeconds = 10f;
    private static readonly Vector3 WatchPosition = Vector3.Zero;
    private static readonly Vector3 KittiwakePosition = new(0f, 0f, 1660f);
    private static readonly Vector3 LegacyPosition = new(-1120f, 0f, 860f);

    protected override Task RunTest()
    {
        var scene = GD.Load<PackedScene>(WeatherScenePath)
            ?? throw new InvalidOperationException($"Missing weather scene {WeatherScenePath}.");
        WithWeather(scene, VerifyDailyClimate);
        WithWeather(scene, VerifyShowerCapacity);
        WithWeather(scene, VerifyDirectorControls);
        WithWeather(scene, VerifyVoyageOrigin);
        WithWeather(scene, VerifyEvacuation);
        WithWeather(scene, VerifyBaselineEscalation);
        GD.Print("Regional wind, shower capacity, director controls, evacuation, baseline escalation, rebasing and swell passed.");
        Quit();
        return Task.CompletedTask;
    }

    private void WithWeather(PackedScene scene, Action<Weather> verify)
    {
        var weather = scene.Instantiate<Weather>();
        try
        {
            Root.AddChild(weather);
            verify(weather);
        }
        finally
        {
            weather.Free();
        }
    }

    private static void VerifyDailyClimate(Weather weather)
    {
        Require(weather.RegionalClimate != null && weather.RegionalClimateEnabled,
            "The weather scene must enable its regional climate resource.");
        Require(weather.ControlMode == WeatherControlMode.Automatic && weather.CurrentProcess?.ResourcePath == SeaBreezePath,
            "The weather scene must open in automatic sea breeze.");
        var openingStage = weather.CurrentStage;
        var authoredSwell = openingStage.CompileSwell();
        var fft = weather.GetNode<FftSea>("Sea/FFTSea");
        var openingSwell = fft.TargetSwell;
        Require(MatchesSwellSource(openingSwell.Primary, authoredSwell.Primary) &&
            MatchesSwellSource(openingSwell.Secondary, authoredSwell.Secondary), "The authored sea-breeze swell was lost at startup.");
        Advance(weather, 1d / 60d);
        Require(fft.TargetSwell == openingSwell, "The offshore swell jumped on the first frame.");

        VerifyWindEvolution(weather);
        Require(weather.CurrentStage == openingStage && !fft.TargetSwell.Primary.Heading.IsEqualApprox(openingSwell.Primary.Heading),
            "Hours of prevailing wind evolution must turn the long swell within the same sea-breeze stage.");
    }

    private static bool MatchesSwellSource(SwellSource actual, SwellSource authored) =>
        actual.Heading.IsEqualApprox(authored.Heading) && actual.PeakPeriodSeconds == authored.PeakPeriodSeconds &&
        actual.SignificantHeightMeters == authored.SignificantHeightMeters && actual.SpreadPower == authored.SpreadPower;

    private static void VerifyWindEvolution(Weather weather)
    {
        var initial = weather.SampleClimateAt(WatchPosition).Synoptic;
        bool prevailingWindTurned = false;
        bool spatiallyDistinct = false;
        for (int hour = 1; hour <= DailySampleHours; hour++)
        {
            Advance(weather, GameHourSeconds);
            var synoptic = weather.SampleClimateAt(WatchPosition).Synoptic;
            Require(weather.RegionalClimateActive && Math.Abs(synoptic.ClimateHours - initial.ClimateHours - hour) < 1e-4,
                $"The climate did not advance by {hour} game hours with IslandClock.");
            float bearing = synoptic.PrevailingWind.FromDegrees;
            prevailingWindTurned |= BearingDistance(initial.PrevailingWind.FromDegrees, bearing) >= MinimumPrevailingTurnDegrees &&
                BearingDistance(HorizontalWind.DefaultBearing, bearing) >= MinimumPrevailingTurnDegrees;
            spatiallyDistinct |= HasDailyWindContrast(weather);
        }
        Require(prevailingWindTurned, "Automatic prevailing wind did not evolve away from the 234-degree baseline.");
        Require(spatiallyDistinct, "WATCH, Kittiwake and LEGACY did not show distinct local wind speeds and bearings.");
    }

    private static bool HasDailyWindContrast(Weather weather)
    {
        var watch = weather.SampleClimateAt(WatchPosition).LocalWind;
        var kittiwake = weather.SampleClimateAt(KittiwakePosition).LocalWind;
        var legacy = weather.SampleClimateAt(LegacyPosition).LocalWind;
        Require(IsDailyWind(watch) && IsDailyWind(kittiwake) && IsDailyWind(legacy),
            $"Daily winds (WATCH {watch.Speed}, Kittiwake {kittiwake.Speed}, LEGACY {legacy.Speed}) must remain within 1–14 m/s.");
        float speedSpread = MathF.Max(watch.Speed, MathF.Max(kittiwake.Speed, legacy.Speed)) -
            MathF.Min(watch.Speed, MathF.Min(kittiwake.Speed, legacy.Speed));
        return watch != kittiwake && watch != legacy && kittiwake != legacy &&
            speedSpread >= RegionalClimateField.SpatialWindSpeedThresholdMps &&
            (BearingDistance(watch.FromDegrees, kittiwake.FromDegrees) >= RegionalClimateField.SpatialWindBearingThresholdDegrees ||
             BearingDistance(watch.FromDegrees, legacy.FromDegrees) >= RegionalClimateField.SpatialWindBearingThresholdDegrees ||
             BearingDistance(kittiwake.FromDegrees, legacy.FromDegrees) >= RegionalClimateField.SpatialWindBearingThresholdDegrees);
    }

    private static bool IsDailyWind(WindReading wind) => wind.Speed is >= 1f and <= 14f;

    private static float BearingDistance(float first, float second) =>
        Mathf.RadToDeg(Mathf.Abs(Mathf.AngleDifference(Mathf.DegToRad(first), Mathf.DegToRad(second))));

    private static void VerifyVoyageOrigin(Weather weather)
    {
        weather.Sea.EnableVoyage();
        var offshore = new Vector3(6000f, 0f, -6000f);
        var before = weather.WindAt(offshore);
        var origin = new Vector2(1024f, -512f);
        weather.SetVoyageOrigin(origin);
        var shifted = weather.WindAt(offshore - new Vector3(origin.X, 0f, origin.Y));
        Require(shifted == before, $"Wind at {offshore} changed from {before} to {shifted} after rebasing.");
        Require(weather.WindVariesWithin(Vector2.Zero, 1500f), "A kilometre-scale wind footprint should use spatial sampling.");
        Require(!weather.WindVariesWithin(Vector2.Zero, 0f), "A point wind sample should prune spatial sampling.");
    }

    private static void VerifyShowerCapacity(Weather weather)
    {
        for (int hour = 0; hour < IslandClock.HoursPerDay && weather.ClimateShowerCount == 0; hour++)
            Advance(weather, GameHourSeconds);
        Require(weather.ClimateShowerCount > 0, "Automatic climate did not spawn a shower in one game day.");

        var leases = new List<IDisposable>(GameplayStormSlots);
        try
        {
            for (int slot = 0; slot < GameplayStormSlots; slot++)
                leases.Add(SpawnGameplayStorm(weather, slot));
            Require(weather.EventStormCount == GameplayStormSlots && weather.ClimateShowerCount == 0,
                "The four gameplay storms must take precedence over all climate shower leases.");
            VerifyFifthStormIsRejected(weather);
        }
        finally
        {
            foreach (var lease in leases) lease.Dispose();
        }
    }

    private static IDisposable SpawnGameplayStorm(Weather weather, int slot) =>
        weather.SpawnStormCell(WeatherCellKind.Thundershower, new Vector2(1000f * (slot + 1), -2000f), GameHourSeconds, slot);

    private static void VerifyFifthStormIsRejected(Weather weather)
    {
        IDisposable overflow;
        try
        {
            overflow = SpawnGameplayStorm(weather, GameplayStormSlots);
        }
        catch (InvalidOperationException)
        {
            Require(weather.EventStormCount == GameplayStormSlots, "Rejecting the fifth storm removed an existing gameplay lease.");
            return;
        }
        overflow.Dispose();
        throw new InvalidOperationException("A fifth concurrent gameplay storm exceeded the four available slots.");
    }

    private static void VerifyDirectorControls(Weather weather)
    {
        Advance(weather, GameHourSeconds);
        weather.SetDirectorClimateBlend(0f, 0f, BlendSeconds);
        VerifySmoothBlend(weather, (1f, 1f), (0f, 0f), "Director fade-out");
        weather.SetDirectorClimateBlend(1f, 0.5f, BlendSeconds);
        VerifySmoothBlend(weather, (0f, 0f), (1f, 0.5f), "Director fade-in");
        weather.ClearDirectorClimateBlend(BlendSeconds);
        VerifySmoothBlend(weather, (1f, 0.5f), (1f, 1f), "Release director control");

        var manualWind = new HorizontalWind(72f, 8f);
        weather.SetWindOverride(manualWind.FromDegrees, manualWind.Speed);
        RequireClimateWeights(weather, 0f, 1f, "Manual wind override");
        Require(weather.WindAt(WatchPosition) == manualWind && weather.WindAt(KittiwakePosition) == manualWind,
            "A manual wind override must replace spatial wind.");

        weather.ReplayPreview(WeatherPreset.SeaBreeze);
        RequireClimateWeights(weather, 0f, 0f, "Sea-breeze snapshot replay");
    }

    private static void VerifySmoothBlend(Weather weather, (float Wind, float Shower) from,
        (float Wind, float Shower) target, string transition)
    {
        RequireClimateWeights(weather, from.Wind, from.Shower, transition);
        Advance(weather, BlendSeconds / 2f);
        Require(IsBetweenBlendEndpoints(weather.RegionalClimateWindWeight, from.Wind, target.Wind) &&
            IsBetweenBlendEndpoints(weather.RegionalClimateShowerWeight, from.Shower, target.Shower),
            $"{transition} did not interpolate both weights at the midpoint.");
        Advance(weather, BlendSeconds / 2f);
        RequireClimateWeights(weather, target.Wind, target.Shower, transition);
    }

    private static bool IsBetweenBlendEndpoints(float value, float from, float target) =>
        from == target ? Mathf.IsEqualApprox(value, from) : value > MathF.Min(from, target) && value < MathF.Max(from, target);

    private static void VerifyEvacuation(Weather weather)
    {
        var process = GD.Load<WeatherProcess>(EvacuationProcessPath)
            ?? throw new InvalidOperationException($"Missing evacuation process {EvacuationProcessPath}.");
        Require(weather.Clock.SetHour(EvacuationDirector.OpeningHour) == Error.Ok, "Could not install evacuation opening time.");
        weather.PlayProcess(process);
        weather.StartCloudWallFrom(225f, 15000f, 15f, mature: true);
        for (int index = 0; index < 3; index++)
        {
            var stage = process.Stages[index];
            Require(weather.CurrentStage == stage, $"Evacuation did not enter stage {index + 1}.");
            RequireClimateWeights(weather, 0f, 0f, stage.DisplayName);
            double half = stage.DurationSeconds / 2d;
            Advance(weather, half);
            RequireClimateWeights(weather, 0f, 0f, stage.DisplayName);
            Advance(weather, half);
        }

        Require(weather.CurrentStage == process.Stages[3] && weather.CurrentStage.DisplayName == "晴空待风",
            "Evacuation did not reach the clear prefrontal stage.");
        Advance(weather, 30d);
        Require(weather.CloudWallActive && weather.CloudWallDistanceAt(WatchPosition) > 0f,
            "The mature cloud wall must still be approaching in the clear stage.");
        RequireClimateWeights(weather, 1f, 0.55f, "Clear prefrontal stage");
        var forecast = weather.ForecastClimateAt(WatchPosition, GameHourSeconds);
        Require(IsFiniteClimate(forecast.Current, forecast.LocalWind) &&
            IsFiniteClimate(forecast.Ahead, forecast.AheadLocalWind) && forecast.Ahead.ClimateHours > forecast.Current.ClimateHours,
            $"The approaching cloud wall must yield a finite current reading and future forecast ({forecast}).");
    }

    private static void VerifyBaselineEscalation(Weather weather)
    {
        var process = GD.Load<WeatherProcess>(EvacuationProcessPath)
            ?? throw new InvalidOperationException($"Missing evacuation process {EvacuationProcessPath}.");
        weather.PlayProcess(process);
        weather.SetBaselineEscalation(StormEscalationProfile.Evacuation);
        var atStart = weather.SampleAt(WatchPosition);
        float lightningStart = weather.CurrentLightningFrequencyScale;
        float hillsStart = weather.Sea.HillWeatherStrength;
        Advance(weather, 360d);
        var at6Min = weather.SampleAt(WatchPosition);
        float lightning6Min = weather.CurrentLightningFrequencyScale;
        float hills6Min = weather.Sea.HillWeatherStrength;
        Advance(weather, 360d);
        var at12Min = weather.SampleAt(WatchPosition);
        float lightning12Min = weather.CurrentLightningFrequencyScale;
        float hills12Min = weather.Sea.HillWeatherStrength;
        Advance(weather, 360d);
        var at18Min = weather.SampleAt(WatchPosition);
        float lightning18Min = weather.CurrentLightningFrequencyScale;
        float hills18Min = weather.Sea.HillWeatherStrength;

        Require(at6Min.WindSpeed > atStart.WindSpeed && at12Min.WindSpeed > at6Min.WindSpeed && at18Min.WindSpeed > at12Min.WindSpeed,
            $"Baseline wind must grow over time: {atStart.WindSpeed:F2} -> {at6Min.WindSpeed:F2} -> {at12Min.WindSpeed:F2} -> {at18Min.WindSpeed:F2}.");
        Require(at6Min.RainRate > atStart.RainRate && at12Min.RainRate > at6Min.RainRate && at18Min.RainRate > at12Min.RainRate,
            $"Baseline rain must grow over time: {atStart.RainRate:F2} -> {at6Min.RainRate:F2} -> {at12Min.RainRate:F2} -> {at18Min.RainRate:F2}.");
        Require(lightning6Min > lightningStart && lightning12Min > lightning6Min && lightning18Min > lightning12Min,
            $"Lightning frequency multiplier must grow over time: {lightningStart:F2} -> {lightning6Min:F2} -> {lightning12Min:F2} -> {lightning18Min:F2}.");
        Require(hills6Min > hillsStart + 0.20f && hills12Min > hills6Min + 0.12f && hills18Min > hills12Min + 0.10f && hills18Min >= 0.99f,
            $"Ocean hill strength must grow progressively over time: {hillsStart:F3} -> {hills6Min:F3} -> {hills12Min:F3} -> {hills18Min:F3}.");
        Require(at18Min.WindSpeed >= StormEscalationProfile.DefaultPeakWindSpeed - 0.1f &&
            at18Min.RainRate >= StormEscalationProfile.DefaultPeakRainRate - 0.1f &&
            Mathf.IsEqualApprox(lightning18Min, StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier),
            $"Peak baseline escalation was not reached at 18 min ({at18Min.WindSpeed:F2} m/s, {at18Min.RainRate:F2} mm/h, lightning {lightning18Min:F2}x).");
        Advance(weather, 360d);
        Require(Mathf.IsEqualApprox(weather.CurrentLightningFrequencyScale, StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier),
            $"Lightning frequency multiplier failed to stay capped at 24 min ({weather.CurrentLightningFrequencyScale:F2}x).");

        weather.SetRainUpgrade(RainUpgradeFeatures.SharedField);
        float sharedRain = weather.RainRateAt(WatchPosition);
        Require(Mathf.Abs(sharedRain - at18Min.RainRate) < 0.25f,
            $"Shared rain field ({sharedRain:F2}) diverged from escalated SampleAt ({at18Min.RainRate:F2}).");

        weather.SetWindOverride(90f, 3f);
        weather.SetRainOverride(0f);
        var manual = weather.SampleAt(WatchPosition);
        Require(Mathf.IsEqualApprox(manual.WindSpeed, 3f) && Mathf.IsEqualApprox(manual.RainRate, 0f),
            $"Manual weather override must take precedence over baseline escalation ({manual}).");

        weather.ClearBaselineEscalation();
        Require(weather.BaselineEscalation == null && Mathf.IsEqualApprox(weather.CurrentLightningFrequencyScale, 1f),
            "ClearBaselineEscalation did not reset active escalation profile.");
    }

    private static bool IsFiniteClimate(SynopticState synoptic, WindReading wind) =>
        float.IsFinite(synoptic.PressureHpa) && float.IsFinite(synoptic.PressureTrendHpaPerHour) &&
        float.IsFinite(wind.FromDegrees) && float.IsFinite(wind.Speed);

    private static void RequireClimateWeights(Weather weather, float wind, float shower, string context)
    {
        Require(Mathf.IsEqualApprox(weather.RegionalClimateWindWeight, wind) &&
            Mathf.IsEqualApprox(weather.RegionalClimateShowerWeight, shower),
            $"{context} expected climate weights ({wind}, {shower}) and received " +
            $"({weather.RegionalClimateWindWeight}, {weather.RegionalClimateShowerWeight}).");
    }

    private static void Advance(Weather weather, double seconds)
    {
        const double maxStep = 10d;
        for (double elapsed = 0d; elapsed < seconds; elapsed += maxStep)
        {
            double step = Math.Min(maxStep, seconds - elapsed);
            weather.Clock._Process(step);
            weather._Process(step);
            weather.Sea._Process(step);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
