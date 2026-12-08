using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Weather;
using SeaState = WatchStation.SeaState;

public partial class WeatherProcessIntegration : AsyncSceneTest
{
    private const int ReplaySeed = 718;
    private Weather _weather;
    private ShaderMaterial _sky;
    private Vector4 Cloud => _sky.GetShaderParameter("storm_cell").AsVector4();
    private float GlobalCover => _sky.GetShaderParameter("mammatus_cover").AsSingle();
    private int Patches => _sky.GetShaderParameter("mammatus_patch_count").AsInt32();
    private Vector4 FirstPatch => _sky.GetShaderParameter("mammatus_patches").AsVector4Array()[0];

    protected override Task RunTest()
    {
        _weather = GD.Load<PackedScene>("res://world/weather/weather.tscn").Instantiate<Weather>();
        Root.AddChild(_weather);
        _sky = _weather.GetNode<MaritimeLight>("MaritimeAir").Clouds;
        Require(_weather.ControlMode == WeatherControlMode.Automatic && _weather.CurrentStage != null,
            "The independent weather scene did not start its automatic process.");
        VerifyOffshoreSwellTarget();
        VerifyMaximumWindSea();
        var landfall = LoadProcess("storm_landfall");
        var offshore = LoadProcess("storm_offshore");
        VerifyLocalReplay(landfall);
        VerifyFormalWeatherResume(landfall);
        VerifyGlobalCover();
        VerifyTracks(landfall, offshore);
        VerifyLocalInfluence();
        VerifyStageEffect();
        VerifyRejectedTransition();
        VerifyIndependentOverrides();
        VerifyIndependentStorm();
        VerifyConcurrentStorms();
        VerifyStormWindIndependence();
        VerifyReentrantStormExpiry();
        VerifyOutflowCoupling();
        VerifyConcurrentDischarges();
        VerifyWindFieldSampling();
        VerifyGameplayTakeover();
        VerifyAtmosphericTakeover();
        VerifyGustCoordinates();
        VerifyOutflowSpeedLimit();
        VerifyInterruptedCellSwitch();
        VerifyFormalCellLife(landfall, 90f, 150f);
        VerifyFormalCellLife(offshore, 90f, 150f);
        VerifyFormalCellLife(LoadProcess("coastal_shower"), 45f, 75f);
        VerifyMammatusRadius(landfall);
        VerifyLeasedCellExpiry();
        _weather.ResumeAutomatic();
        Require(_weather.ControlMode == WeatherControlMode.Automatic && _weather.CurrentStage != null,
            "Returning to automatic weather left the scene without a process.");
        var handle = _weather.AddInfluence(new WeatherInfluence(WeatherArea.Global, 60, rain: RainInfluence.AtLeast(8)));
        _weather.Free();
        Require(!handle.IsActive, "Unloading the island left a live weather influence.");
        GD.Print("Weather scene replay, regional cloud coverage, island rain tracks and cancellable influences passed.");
        Quit();
        return Task.CompletedTask;
    }

    private static WeatherProcess LoadProcess(string name) =>
        GD.Load<WeatherProcess>($"res://world/weather/processes/{name}.tres");

    private void VerifyFormalCellLife(WeatherProcess process, float formation, float dissipation)
    {
        double lifetime = process.Stages.TakeWhile(stage => stage.Cell != WeatherCellKind.None).Sum(stage => stage.DurationSeconds);
        _weather.PlayProcess(process, ReplaySeed);
        var start = Cloud;
        Require(start.Z == 0f, $"{process.DisplayName} starts with an opaque cell.");
        Advance(formation / 2);
        var building = Cloud;
        Require(building.Z is > 0f and < 1f && (building.X != start.X || building.Y != start.Y),
            "A developing cell must gain opacity and travel.");
        Advance(formation / 2);
        Require(Cloud.Z > 0.99f, "The cell did not reach maturity.");
        Advance(lifetime - formation - dissipation / 2);
        var departing = Cloud;
        var evolution = _sky.GetShaderParameter("storm_evolution").AsVector4();
        Require(departing.Z is > 0f and < 0.8f && evolution.Z < 0.8f, "Rain did not weaken before the cloud dispersed.");
        Advance(dissipation / 2 - 1);
        Require(Cloud.Z < 0.01f && (Cloud.X != departing.X || Cloud.Y != departing.Y),
            "The cell did not continue moving while dissipating.");
        Advance(1);
        Require(Cloud.Z == 0f, "A retired cell survived the recovery boundary.");
    }

    private void VerifyMammatusRadius(WeatherProcess process)
    {
        _weather.PlayProcess(process, ReplaySeed);
        Advance(process.Stages.Take(3).Sum(stage => stage.DurationSeconds));
        Require(Mathf.IsEqualApprox(FirstPatch.Z, 14f), "The radius snapped on the departure boundary.");
        Advance(15);
        Require(FirstPatch.Z is > 11f and < 14f, "The departing footprint did not interpolate.");
        Advance(32);
        Require(Mathf.IsEqualApprox(FirstPatch.Z, 11f), "The departing footprint missed its authored radius.");
    }

    private void VerifyOffshoreSwellTarget()
    {
        var fft = _weather.GetNode<FftSea>("Sea/FFTSea");
        var breeze = fft.TargetSwell;
        var entry = _weather.Previews.Single(preview => preview.Preset == WeatherPreset.Mammatus).Stages[0];
        var expected = entry.CompileSwell();
        _weather.ReplayPreview(WeatherPreset.Mammatus);
        var prefrontal = fft.TargetSwell;
        Require(_weather.CurrentWeather == SeaState.BlueHour && prefrontal != breeze &&
            prefrontal.Primary.Heading.IsEqualApprox(expected.Primary.Heading) &&
            prefrontal.Secondary.Heading.IsEqualApprox(expected.Secondary.Heading) &&
            prefrontal.Primary.PeakPeriodSeconds == expected.Primary.PeakPeriodSeconds &&
            prefrontal.Secondary.PeakPeriodSeconds == expected.Secondary.PeakPeriodSeconds &&
            prefrontal.Primary.SignificantHeightMeters == expected.Primary.SignificantHeightMeters &&
            prefrontal.Secondary.SignificantHeightMeters == expected.Secondary.SignificantHeightMeters &&
            prefrontal.Primary.SpreadPower == expected.Primary.SpreadPower &&
            prefrontal.Secondary.SpreadPower == expected.Secondary.SpreadPower,
            "Changing stages within fair sea state did not install the authored swell profile.");
        _weather.SetWindOverride(32f, 0f);
        Advance(2);
        Require(_weather.Conditions.WindSpeed == 0f && fft.TargetSwell == prefrontal,
            "Stopping the local wind changed the offshore swell target.");
        _weather.ReplayPreview(WeatherPreset.SeaBreeze);
        Require(fft.TargetSwell == breeze, "Replaying the sea breeze did not restore its offshore swell target.");
    }

    private void VerifyMaximumWindSea()
    {
        const float SettleSeconds = 48f;
        const float Tolerance = 0.001f;
        var sea = _weather.Sea;
        var fft = sea.GetNode<FftSea>("FFTSea");
        sea._Process(SettleSeconds);
        var authored = fft.TargetSwell;
        var before = fft.RmsMeters;
        float hillsBefore = sea.HillWeatherStrength;

        _weather.Clock.SetRateMultiplier(0);
        _weather.SetRainOverride(0f);
        _weather.SetWindOverride(_weather.TargetConditions.WindFromDegrees, WindReading.MaximumSpeed);
        sea._Process(1);
        Require(sea.HillWeatherStrength == hillsBefore && fft.RmsMeters.IsEqualApprox(before),
            "Changing wind while paused moved the sea amplitude.");

        _weather.Clock.SetRateMultiplier(1);
        sea._Process(SettleSeconds);
        var after = fft.RmsMeters;
        Require(_weather.CurrentWeather == SeaState.BlueHour && fft.TargetSwell == authored && _weather.Conditions.RainRate == 0f,
            "A wind override changed the authored sea state, incoming sources, or rain.");
        Require(sea.HillWeatherStrength >= 1f - Tolerance && after.Y > before.Y &&
            Mathf.Abs(after.X - OffshoreSwellState.Storm.RmsMeters) <= Tolerance,
            "Maximum dry wind did not bring the long swell and hills to full strength and grow the short-wave bands.");
        GD.Print($"Dry maximum wind: swell {before.X:F3} → {after.X:F3} m RMS, wind waves {before.Y:F3} → {after.Y:F3} m RMS, hills {hillsBefore:F3} → {sea.HillWeatherStrength:F3}.");
    }

    private void VerifyLocalReplay(WeatherProcess storm)
    {
        var snapshot = ReplayToLocalCloud(storm);
        _weather.Clock.SetRateMultiplier(0);
        _weather._Process(storm.Stages[1].DurationSeconds);
        Require(_weather.CurrentStage == storm.Stages[1] && Cloud == snapshot.Cell && FirstPatch == snapshot.Patch,
            "Pausing the environment moved the cloud, changed coverage, or advanced the process.");
        _weather.Clock.SetRateMultiplier(1);
        var replay = ReplayToLocalCloud(storm);
        Require(replay.Cell.IsEqualApprox(snapshot.Cell) && replay.Patch.IsEqualApprox(snapshot.Patch),
            $"Identical process and seed diverged: {snapshot} versus {replay}.");
    }

    private (Vector4 Cell, Vector4 Patch) ReplayToLocalCloud(WeatherProcess storm)
    {
        SettleClearSky();
        _weather.PlayProcess(storm, ReplaySeed);
        Require(_weather.ControlMode == WeatherControlMode.Directed && _weather.CurrentProcess == storm &&
            _weather.CurrentStage == storm.Stages[0], "Specified weather did not restart at its opening stage.");
        Advance(storm.Stages[0].DurationSeconds + storm.Stages[1].DurationSeconds * 0.5);
        Require(_weather.CurrentStage == storm.Stages[1] && Patches == 1 && GlobalCover == 0,
            "Local mammatus did not arrive as a single patch over the storm.");
        var patch = FirstPatch;
        var cloud = Cloud;
        Require(new Vector2(patch.X, patch.Y).DistanceTo(new(cloud.X, cloud.Y)) < 0.1f &&
            patch.Z > 0 && patch.W > 0, $"Mammatus footprint does not follow its active cloud: {cloud}, {patch}.");
        return (cloud, patch);
    }

    private void VerifyFormalWeatherResume(WeatherProcess storm)
    {
        SettleClearSky();
        _weather.PlayProcess(storm, -ReplaySeed);
        const double toSquall = 25.5;
        Advance(storm.Stages[0].DurationSeconds + storm.Stages[1].DurationSeconds - toSquall);
        var saved = _weather.CaptureFormalResume();
        var cell = new Vector2(Cloud.X, Cloud.Y);
        Require(saved is { Mode: OffshoreWeatherMode.Directed, StageIndex: 1, PlacementSeed: -ReplaySeed } &&
            _weather.IsFormalSquallApproaching(60) && !_weather.IsFormalSquallApproaching(20),
            "The formal weather snapshot lost its position, seed, or squall timing.");
        _weather.ReplayPreview(WeatherPreset.Squall);
        Require(_weather.CaptureFormalResume() == null && !_weather.IsFormalSquallApproaching(60),
            "A weather preview became an eligible formal storm.");
        int changes = 0;
        double clock = _weather.Clock.PlaybackSeconds;
        void CountChange() => changes++;
        _weather.ProgramChanged += CountChange;
        try { _weather.RestoreFormalResume(saved); }
        finally { _weather.ProgramChanged -= CountChange; }
        Require(_weather.CaptureFormalResume() == saved && _weather.CurrentStage == storm.Stages[1] && changes == 1 &&
            _weather.Clock.PlaybackSeconds == clock && new Vector2(Cloud.X, Cloud.Y).DistanceTo(cell) < 1f,
            "The restored storm must notify once, preserve island time, and rebuild its advancing cell.");
        VerifyAutomaticWeatherResume(storm, saved, toSquall);
    }

    private void VerifyAutomaticWeatherResume(WeatherProcess storm, OffshoreWeatherResume saved, double toSquall)
    {
        const float OutflowWindTolerance = 0.35f;
        _weather.RestoreFormalResume(saved with { Mode = OffshoreWeatherMode.Automatic });
        Advance(toSquall + 12.75);
        var squall = _weather.CaptureFormalResume();
        Require(squall is { Mode: OffshoreWeatherMode.Automatic, StageIndex: 2, StageElapsed: 12.75 } &&
            _weather.CurrentWeather == SeaState.Squall && !_weather.IsFormalSquallApproaching(60),
            "Restored automatic weather did not reach the squall at the remaining stage boundary.");
        var wind = _weather.Conditions.Velocity;
        var outsideStorm = _weather.GlobalPosition + Vector3.Back * 90000f;
        _weather.ReplayPreview(WeatherPreset.DeadCalm);
        _weather.RestoreFormalResume(squall);
        var resumedWind = _weather.Conditions.Velocity;
        Require(_weather.CaptureFormalResume() == squall && _weather.CurrentWeather == SeaState.Squall &&
            _weather.WindAt(outsideStorm).Speed == storm.Stages[2].Air.WindSpeed &&
            resumedWind.DistanceTo(wind) < OutflowWindTolerance,
            $"Restoring the active squall changed local wind from {wind} to {resumedWind}.");
        Advance(storm.Stages.Skip(2).Sum(stage => stage.DurationSeconds) - squall.StageElapsed);
        Require(_weather.ControlMode == WeatherControlMode.Automatic && _weather.CurrentProcess != storm,
            "Automatic weather repeated its restored program instead of choosing a different one.");
    }

    private void VerifyGlobalCover()
    {
        var process = LoadProcess("global_mammatus");
        _weather.PlayProcess(process, ReplaySeed);
        Advance(30);
        float spreading = GlobalCover;
        Require(spreading > 0 && spreading < process.Stages[0].MammatusStrength,
            "The 75-second cloud spread jumped to its full stage strength.");
        Advance(process.Stages[0].DurationSeconds - 30 + process.Stages[1].DurationSeconds * 0.5);
        Require(_weather.CurrentStage == process.Stages[1] && Patches == 0 && GlobalCover > 0.5f,
            "Global mammatus failed to cover the sky or retained the earlier local patch.");
        Advance(process.Stages[1].DurationSeconds * 0.5 + 25);
        Require(_weather.CurrentStage == process.Stages[2] && GlobalCover > process.Stages[2].MammatusStrength &&
            GlobalCover < process.Stages[1].MammatusStrength, "Cloud clearance skipped the configured 50-second transition.");
    }

    private void VerifyTracks(WeatherProcess landfall, WeatherProcess offshore)
    {
        var hit = SampleTrack(landfall);
        var miss = SampleTrack(offshore);
        GD.Print($"Peak island rainfall: landfall {hit.PeakRain:F1} mm/h, offshore {miss.PeakRain:F1} mm/h.");
        Require(hit.Squall && !miss.Squall && hit.PeakRain > 5 && miss.PeakRain < 0.1f,
            $"Expected wet landfall and dry offshore passage. Island peaks were {hit} and {miss}.");
    }

    private (float PeakRain, bool Squall) SampleTrack(WeatherProcess process)
    {
        _weather.PlayProcess(process, ReplaySeed);
        float peakRain = 0;
        bool sawSquall = false;
        double stormSeconds = process.Stages.TakeWhile(stage => stage.Cell != WeatherCellKind.None)
            .Sum(stage => stage.DurationSeconds);
        for (double elapsed = 0; elapsed < stormSeconds; elapsed += 10)
        {
            _weather._Process(Math.Min(10, stormSeconds - elapsed));
            sawSquall |= _weather.CurrentWeather == SeaState.Squall;
            peakRain = Math.Max(peakRain, _weather.SampleAt(_weather.GlobalPosition).RainRate);
        }
        return (peakRain, sawSquall);
    }

    private void VerifyLocalInfluence()
    {
        _weather.PlayProcess(LoadProcess("sea_breeze"), ReplaySeed);
        Advance(20);
        var island = _weather.GlobalPosition;
        var coast = island + new Vector3(150, 0, 20);
        var baseline = _weather.SampleAt(island);
        using var influence = _weather.AddInfluence(new WeatherInfluence(
            WeatherArea.Circle(new Vector2(coast.X, coast.Z), 20, 5), 120,
            wind: new HorizontalWind(0, 0), rain: RainInfluence.AtLeast(48), fadeInSeconds: 0, fadeOutSeconds: 0));
        _weather._Process(0);
        var local = _weather.SampleAt(coast);
        Require(local.WindSpeed == 0 && local.RainRate >= 48 &&
            _weather.SampleAt(island) == baseline && _weather.Conditions == baseline,
            "A local wind/rain override failed to stay within its footprint.");
        VerifyLocalRainFog(island, coast);
        influence.Dispose();
        _weather._Process(0);
        Require(_weather.SampleAt(coast) == baseline, "Cancelling an immediate influence left a stale local override.");
    }

    private void VerifyLocalRainFog(Vector3 dry, Vector3 wet)
    {
        const float RainExtinctionScale = 0.75f;
        var environment = _weather.GetNode<MaritimeLight>("MaritimeAir").Environment;
        var eye = new Camera3D { Position = dry };
        Root.AddChild(eye);
        eye.MakeCurrent();
        _weather._Process(0);
        float dryDensity = environment.FogDensity;
        eye.GlobalPosition = wet;
        _weather._Process(0);
        Require(Mathf.IsEqualApprox(environment.FogDensity, dryDensity * RainExtinctionScale),
            "Distance fog failed to thin when the camera moved into local rain.");
        eye.GlobalPosition = dry;
        _weather._Process(0);
        Require(Mathf.IsEqualApprox(environment.FogDensity, dryDensity),
            "Dry air retained the distance fog reduction outside the rain area.");
        eye.Free();
    }

    private void VerifyStageEffect()
    {
        using var rain = new WeatherRainAreaEffect
        {
            CenterOffsetMeters = new Vector2(-130, 70), RadiusMeters = 30, FeatherMeters = 6, RainRate = 48
        };
        using var wet = new WeatherStage { DisplayName = "Coastal rain", DurationSeconds = 12, Effects = { rain } };
        using var dry = new WeatherStage { DisplayName = "Dry", DurationSeconds = 10 };
        using var process = new WeatherProcess { DisplayName = "Rain area", Stages = { wet, dry } };
        var island = _weather.GlobalPosition;
        var coast = island + new Vector3(rain.CenterOffsetMeters.X, 0, rain.CenterOffsetMeters.Y);
        _weather.PlayProcess(process, ReplaySeed);
        Advance(2);
        Require(_weather.SampleAt(coast).RainRate == rain.RainRate && _weather.SampleAt(island).RainRate == 0,
            "The authored rain area failed to stay at the stage's island-relative position.");
        Advance(wet.DurationSeconds);
        Require(_weather.CurrentStage == dry && _weather.SampleAt(coast).RainRate == 0,
            "The authored area remained after its stage ended.");
        _weather.PlayProcess(process, ReplaySeed);
        Advance(2);
        _weather.PlayProcess(LoadProcess("sea_breeze"), ReplaySeed);
        Advance(2);
        Require(_weather.SampleAt(coast).RainRate == 0, "Taking over mid-stage failed to release its rain area.");
    }

    private partial class RejectedStageEffect : WeatherStageEffect
    {
        public override StageInfluenceFactory Compile() =>
            (frame, duration) => throw new InvalidOperationException("Unplaceable test effect.");
    }

    private void VerifyRejectedTransition()
    {
        _weather.PlayProcess(LoadProcess("sea_breeze"));
        Advance(20);
        var prior = _weather.CurrentProcess;
        using var rain = new WeatherRainAreaEffect { RainRate = 85 };
        using var reject = new RejectedStageEffect();
        using var stage = new WeatherStage { DisplayName = "Rejected", Sea = SeaState.Squall, Effects = { rain, reject } };
        using var process = new WeatherProcess { DisplayName = "Rejected", Stages = { stage } };
        var before = _weather.Conditions;
        int changes = 0;
        void CountChange() => changes++;
        _weather.ProgramChanged += CountChange;
        try
        {
            try { _weather.PlayProcess(process); }
            catch (InvalidOperationException error) when (error.Message == "Unplaceable test effect.") { }
        }
        finally { _weather.ProgramChanged -= CountChange; }
        Advance(1);
        Require(changes == 0 && _weather.CurrentProcess == prior && _weather.Conditions == before,
            "A rejected stage published a change, leaked its first effect, or displaced the prior program.");
    }

    private void VerifyIndependentOverrides()
    {
        _weather.ReplayPreview(WeatherPreset.SeaBreeze);
        Advance(_weather.TransitionSeconds);
        _weather.ReplayPreview(WeatherPreset.Squall);
        Advance(_weather.TransitionSeconds / 4);
        var wind = _weather.Conditions.WindSpeed;
        _weather.SetRainOverride(19);
        Require(_weather.Conditions.WindSpeed == wind && _weather.Conditions.RainRate == 19,
            "Setting rain snapped the wind to its destination.");
        Advance(_weather.TransitionSeconds / 4);
        Require(_weather.Conditions.WindSpeed > wind && _weather.Conditions.RainRate == 19,
            "Setting rain interrupted the wind transition.");
        _weather.ReplayPreview(WeatherPreset.SeaBreeze);
        Advance(_weather.TransitionSeconds / 4);
        var rain = _weather.Conditions.RainRate;
        _weather.SetWindOverride(135, 9);
        Require(_weather.Conditions.RainRate == rain, "Setting wind snapped the rain to its destination.");
        Advance(_weather.TransitionSeconds / 4);
        Require(_weather.Conditions.RainRate < rain && _weather.Conditions.Wind == new HorizontalWind(135, 9),
            "Setting wind interrupted the rain transition.");
    }

    private void VerifyIndependentStorm()
    {
        var fair = LoadProcess("sea_breeze");
        _weather.PlayProcess(fair, ReplaySeed);
        Advance(15);
        var island = _weather.GlobalPosition;
        var offshore = island + new Vector3(8000, 0, -1000);
        var baseline = _weather.SampleAt(island);
        using var cell = _weather.SpawnStormCell(WeatherCellKind.Thundershower,
            new Vector2(offshore.X, offshore.Z), 100, ReplaySeed);
        Advance(15);
        Require(_weather.CurrentProcess == fair && _weather.CurrentWeather == SeaState.BlueHour &&
            _weather.SampleAt(island) == baseline && _weather.SampleAt(offshore).RainRate > baseline.RainRate,
            "Adding a shower failed to produce rain offshore while preserving island weather.");
        cell.Dispose();
        Advance(10);
        Require(_weather.SampleAt(offshore).RainRate == baseline.RainRate, "Cancelled offshore shower kept producing rain.");
    }

    private void VerifyGameplayTakeover()
    {
        using var approach = new WeatherStage { DisplayName = "Approach", DurationSeconds = 2 };
        using var storm = new WeatherStage { DisplayName = "Storm", Sea = SeaState.Squall, DurationSeconds = 3 };
        using var process = new WeatherProcess { DisplayName = "Mission", Stages = { approach, storm } };
        void React(SeaState state)
        {
            if (state == SeaState.Squall) _weather.SelectPreset(WeatherPreset.DeadCalm);
        }
        _weather.SeaChanged += React;
        _weather.PlayProcess(process);
        _weather._Process(10);
        _weather.SeaChanged -= React;
        Require(_weather.ControlMode == WeatherControlMode.PresetPreview && _weather.CurrentWeather == SeaState.DeadCalm,
            "An expired stage overrode a gameplay takeover in the same time step.");
    }

    private void VerifyAtmosphericTakeover()
    {
        _weather.ReplayPreview(WeatherPreset.Mammatus);
        Advance(_weather.MammatusBuildSeconds);
        using var rain = new WeatherRainAreaEffect { RainRate = 85 };
        using var stage = new WeatherStage { DisplayName = "Rescue shower", DurationSeconds = 8, Effects = { rain } };
        using var rescue = new WeatherProcess { DisplayName = "Rescue", Stages = { stage } };
        bool requested = false;
        void TakeOver(AirConditions conditions)
        {
            if (requested) return;
            requested = true;
            _weather.PlayProcess(rescue);
        }
        _weather.TargetConditionsChanged += TakeOver;
        try { _weather._Process(20); }
        finally { _weather.TargetConditionsChanged -= TakeOver; }
        _weather._Process(1);
        Require(requested && _weather.CurrentProcess == rescue && _weather.Conditions.RainRate == rain.RainRate,
            "A gust observer's newly installed effect was aged by the preceding program's consumed time.");
    }

    private void Advance(double seconds)
    {
        const double step = 10;
        for (double elapsed = 0; elapsed < seconds; elapsed += step)
            _weather._Process(Math.Min(step, seconds - elapsed));
    }

    private void SettleClearSky()
    {
        _weather.ReplayPreview(WeatherPreset.SeaBreeze);
        Advance(150);
    }

    private void VerifyInterruptedCellSwitch()
    {
        SettleClearSky();
        _weather.ReplayPreview(WeatherPreset.Supercell);
        Advance(90);
        var tower = Cloud;
        _weather.ReplayPreview(WeatherPreset.Thundershower);
        Require(Cloud == tower, "Switching to a shower replaced the active tower in one frame.");
        Advance(30);
        var fading = Cloud;
        Require(fading.Z > 0f && fading.Z < tower.Z, "The tower did not start to dissipate.");
        _weather.ReplayPreview(WeatherPreset.SeaBreeze);
        Require(Cloud == fading, "Interrupting a transition changed the departing cell immediately.");
        Advance(165);
        Require(Cloud.Z == 0f && _weather.Preset == WeatherPreset.SeaBreeze,
            "The superseded shower appeared after the transition to fair weather.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
