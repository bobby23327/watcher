using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Watcher.Domain.Weather;
using SeaState = WatchStation.SeaState;

public partial class Weather
{
    private const float ClimateShowerCutoff = 0.01f;
    private const double ClimateShowerPollSeconds = 0.5d;
    private const uint DeadCalmChancePercent = 12u;
    private const double ClimateSwellResponseHours = 2.5d;
    private const float ClimateSwellHeightResponse = 0.05f;
    private const float SwellBearingStepDegrees = 6f, SwellHeightStepMeters = 0.12f;
    private const float LocalSeaWindResponseSeconds = 3f;
    private const float SeaWindSpeedStepMps = 0.2f, SeaWindBearingStepDegrees = 1.5f;
    private const double SecondsPerClimateHour = IslandClock.DaySeconds / (double)IslandClock.HoursPerDay;

    [Export]
    public RegionalClimateConfig RegionalClimate
    {
        get => _regionalClimate;
        set
        {
            if (_regionalClimate == value) return;
            if (_activeStage == null) _regionalClimate = value;
            else InstallRegionalClimate(value);
        }
    }
    private RegionalClimateConfig _regionalClimate;
    private RegionalClimateField _climateField;
    private readonly ClimateBlendState _climateBlend = new();
    private bool _regionalClimateEnabled = true;
    private float? _directorClimateWindWeight, _directorClimateShowerWeight;
    private float _directorClimateTransitionSeconds = WeatherStage.DefaultRegionalClimateTransitionSeconds;
    private double _climateOffsetSeconds;
    private WeatherProcess _climateBreezeProcess, _legacyShowerProcess;
    private int[] _majorClimateProcesses;
    private int _deadCalmProcessIndex = -1;
    private bool _playingAutomaticMajor;
    private double _lastMajorEndedAt = double.NegativeInfinity;
    private int _lastClimateShowerWindow = -1;
    private double _climateShowerPollRemaining;
    private bool _climateShowerWarmupPending;
    private readonly ConditionalWeakTable<StormEvent, VoyageClimateShowerLease> _climateShowerLeases = new();
    private float _laggedSwellBearing, _laggedSwellHeight;
    private float _publishedSwellBearing, _publishedSwellHeight;
    private Vector2? _filteredLocalSeaWind;

    public bool RegionalClimateEnabled
    {
        get => RegionalClimate != null && _regionalClimateEnabled;
        set
        {
            if (_regionalClimateEnabled == value) return;
            _regionalClimateEnabled = value;
            if (_climateField == null || _activeStage == null) return;
            SyncRegionalClimateBlend(_activeStage, immediate: _environmentRate == 0f);
            RefreshAir();
        }
    }

    public bool RegionalClimateActive =>
        RegionalClimateWindWeight > 0f || RegionalClimateShowerWeight > ClimateShowerCutoff;
    public float RegionalClimateWindWeight => _atmosphere.OverridesWind ? 0f : _climateBlend.WindWeight;
    public float RegionalClimateShowerWeight => _atmosphere.OverridesRain ? 0f : _climateBlend.ShowerWeight;
    public double RegionalClimateOffsetSeconds => _climateOffsetSeconds;
    public int ClimateShowerCount
    {
        get
        {
            int count = 0;
            foreach (var storm in _stormEvents)
                if (storm.IsClimateManaged) count++;
            return count;
        }
    }

    private double ClimatePlaybackSeconds => Clock.PlaybackSeconds + _climateOffsetSeconds;
    private RegionalClimateField RequireClimateField() => _climateField
        ?? throw new InvalidOperationException("Regional climate requires an initialized weather station with a climate profile.");

    public SynopticState CurrentSynopticState =>
        RequireClimateField().EvaluateSynoptic(WeatherSeed, ClimatePlaybackSeconds, IslandClock.DaySeconds, Clock.Hour);

    public RegionalClimateReading SampleClimateAt(Vector3 worldPosition)
    {
        if (!worldPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        var field = RequireClimateField();
        double playback = ClimatePlaybackSeconds;
        var chart = ClimateChartPoint(CoastalLayout.Horizontal(worldPosition));
        var wind = field.SampleWindAt(WeatherSeed, chart.East, chart.South, playback, IslandClock.DaySeconds, Clock.Hour, _wall);
        float convection = field.LocalConvectiveIndexAt(WeatherSeed, chart.East, chart.South, playback,
            IslandClock.DaySeconds, Clock.Hour);
        return new(CurrentSynopticState, wind, convection, RegionalClimateWindWeight, RegionalClimateShowerWeight);
    }

    public RegionalClimateForecast ForecastClimateAt(Vector3 worldPosition, double lookaheadSeconds)
    {
        if (!double.IsFinite(lookaheadSeconds) || lookaheadSeconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(lookaheadSeconds));
        var current = SampleClimateAt(worldPosition);
        double playback = ClimatePlaybackSeconds + lookaheadSeconds;
        double hour = ClimateSolarHourAt(playback);
        var chart = ClimateChartPoint(CoastalLayout.Horizontal(worldPosition));
        var ahead = _climateField.EvaluateSynoptic(WeatherSeed, playback, IslandClock.DaySeconds, hour);
        var wind = _climateField.SampleWindAt(WeatherSeed, chart.East, chart.South, playback, IslandClock.DaySeconds, hour, _wall);
        return new(current.Synoptic, ahead, lookaheadSeconds, current.LocalWind, wind,
            current.LocalConvectiveIndex, NearestActiveShower(worldPosition));
    }

    public NearbyShowerForecast? NearestActiveShower(Vector3 worldPosition)
    {
        if (!worldPosition.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldPosition));
        var pointKm = CoastalLayout.Horizontal(worldPosition) * WeatherKilometresPerMetre;
        StormEvent nearest = null;
        float closestSquared = float.PositiveInfinity;
        foreach (var storm in _stormEvents)
        {
            if (!storm.IsClimateManaged || storm.Remaining <= 0d) continue;
            float distanceSquared = storm.Cloud.CenterKm.DistanceSquaredTo(pointKm);
            if (distanceSquared >= closestSquared) continue;
            closestSquared = distanceSquared;
            nearest = storm;
        }
        if (nearest == null) return null;
        var offsetKm = nearest.Cloud.CenterKm - pointKm;
        float bearing = Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(offsetKm.X, -offsetKm.Y)), 360f);
        return new(bearing, offsetKm.Length() / WeatherKilometresPerMetre, nearest.Cloud.ShowerRainCapacity,
            EstimateShowerArrival(nearest, offsetKm));
    }

    private static float EstimateShowerArrival(StormEvent storm, Vector2 offsetKm)
    {
        float distanceSquared = offsetKm.LengthSquared();
        float radiusSquared = CloudWind.ShowerEdgeKm * CloudWind.ShowerEdgeKm;
        if (distanceSquared <= radiusSquared) return 0f;
        var velocity = storm.Cloud.CellVelocity * WeatherKilometresPerMetre;
        float closing = -offsetKm.Dot(velocity);
        float speedSquared = velocity.LengthSquared();
        float crossing = closing * closing - speedSquared * (distanceSquared - radiusSquared);
        if (closing <= 0f || crossing < 0f) return float.PositiveInfinity;
        float arrival = (closing - Mathf.Sqrt(crossing)) / speedSquared;
        return arrival < storm.Remaining ? arrival : float.PositiveInfinity;
    }

    public void SetDirectorClimateBlend(float? windWeight, float? showerWeight,
        float transitionSeconds = WeatherStage.DefaultRegionalClimateTransitionSeconds)
    {
        ValidateDirectorClimateWeight(windWeight, nameof(windWeight));
        ValidateDirectorClimateWeight(showerWeight, nameof(showerWeight));
        if (!float.IsFinite(transitionSeconds) || transitionSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(transitionSeconds));
        _directorClimateWindWeight = windWeight;
        _directorClimateShowerWeight = showerWeight;
        _directorClimateTransitionSeconds = transitionSeconds;
        if (_climateField == null || _activeStage == null) return;
        SyncRegionalClimateBlend(_activeStage, transitionSeconds: transitionSeconds);
        RefreshAir();
    }

    public void ClearDirectorClimateBlend(float transitionSeconds = WeatherStage.DefaultRegionalClimateTransitionSeconds) =>
        SetDirectorClimateBlend(null, null, transitionSeconds);

    private static void ValidateDirectorClimateWeight(float? weight, string name)
    {
        if (weight is float value && (!float.IsFinite(value) || value is < 0f or > 1f))
            throw new ArgumentOutOfRangeException(name);
    }

    public void AdvanceRegionalClimateOffsetHours(double gameHours) =>
        SeekRegionalClimate(_climateOffsetSeconds + gameHours * SecondsPerClimateHour, nameof(gameHours));

    public void ResetRegionalClimateOffset() => SeekRegionalClimate(0d, nameof(RegionalClimateOffsetSeconds));

    private void SeekRegionalClimate(double offsetSeconds, string name)
    {
        if (!double.IsFinite(offsetSeconds)) throw new ArgumentOutOfRangeException(name);
        if (offsetSeconds == _climateOffsetSeconds) return;
        var field = RequireClimateField();
        double playback = Clock.PlaybackSeconds + offsetSeconds;
        double windowSpan = field.Profile.ShowerWindowGameHours * SecondsPerClimateHour;
        if (playback < 0d || !double.IsFinite(playback) || playback / windowSpan >= int.MaxValue)
            throw new ArgumentOutOfRangeException(name);
        _climateOffsetSeconds = offsetSeconds;
        RemoveClimateShowers();
        _climateShowerWarmupPending = false;
        WarmClimateShowers();
        RefreshCell();
    }

    private Func<int, int, int?> InitializeRegionalClimate()
    {
        if (RegionalClimate != null) _climateField = new(RegionalClimate.Read());
        if (Processes.Count > 0) _climateBreezeProcess = Processes[0];
        var major = new List<int>();
        for (int i = 1; i < Processes.Count; i++)
        {
            var process = Processes[i];
            ArgumentNullException.ThrowIfNull(process);
            string path = process.ResourcePath ?? "";
            if (path.EndsWith("/coastal_shower.tres", StringComparison.Ordinal)) _legacyShowerProcess = process;
            else if (path.EndsWith("/dead_calm.tres", StringComparison.Ordinal)) _deadCalmProcessIndex = i;
            else major.Add(i);
        }
        _majorClimateProcesses = major.ToArray();
        return SelectAutomaticClimateProcess;
    }

    private void InstallRegionalClimate(RegionalClimateConfig config)
    {
        var next = config == null ? null : new RegionalClimateField(config.Read());
        _regionalClimate = config;
        _climateField = next;
        _climateBlend.SetImmediate(0f, 0f);
        _climateOffsetSeconds = 0d;
        _climateShowerWarmupPending = false;
        RemoveClimateShowers();
        _playingAutomaticMajor = false;
        _lastMajorEndedAt = double.NegativeInfinity;
        if (next != null)
        {
            TrackAutomaticClimateProgram();
            SyncRegionalClimateBlend(_activeStage, immediate: true);
        }
        SetStageSwell(_activeStage.Swell);
        RefreshCell();
    }

    private int? SelectAutomaticClimateProcess(int lastIndex, int _)
    {
        if (!RegionalClimateEnabled) return null;
        var synoptic = CurrentSynopticState;
        var profile = _climateField.Profile;
        double cooldownHours = (Clock.PlaybackSeconds - _lastMajorEndedAt) / SecondsPerClimateHour;
        if (_playingAutomaticMajor || cooldownHours < profile.MajorStormCooldownGameHours ||
            !synoptic.FavorsMajorStorm(profile.MajorStormInstabilityThreshold)) return 0;
        return ChooseClimateMajor(lastIndex, ClimateSelectionRoll(synoptic.ClimateHours));
    }

    private int ChooseClimateMajor(int lastIndex, uint roll)
    {
        int excluded = Array.IndexOf(_majorClimateProcesses, lastIndex);
        int count = _majorClimateProcesses.Length - (excluded >= 0 ? 1 : 0);
        if (_deadCalmProcessIndex >= 0 && _deadCalmProcessIndex != lastIndex &&
            (count == 0 || roll % 100u < DeadCalmChancePercent)) return _deadCalmProcessIndex;
        if (count == 0) return 0;
        int choice = (int)((roll / 100u) % (uint)count);
        return _majorClimateProcesses[excluded >= 0 && choice >= excluded ? choice + 1 : choice];
    }

    private uint ClimateSelectionRoll(double climateHours)
    {
        ulong bits = BitConverter.DoubleToUInt64Bits(climateHours);
        unchecked
        {
            uint value = (uint)WeatherSeed ^ (uint)bits ^ (uint)(bits >> 32);
            value = (value ^ (value >> 16)) * 0x7FEB352Du;
            value = (value ^ (value >> 15)) * 0x846CA68Bu;
            return value ^ (value >> 16);
        }
    }

    private void BeginStageClimate(CompiledWeatherStage stage, bool first, bool initial)
    {
        if (_climateField == null) return;
        if (first) TrackAutomaticClimateProgram();
        bool restoredAutomatic = first && _restoringFormalProgram && ControlMode == WeatherControlMode.Automatic;
        SyncRegionalClimateBlend(stage, immediate: initial || restoredAutomatic, enteringOpening: first);
    }

    private void TrackAutomaticClimateProgram()
    {
        if (_restoringFormalProgram)
        {
            _climateBlend.SetImmediate(0f, 0f);
            RemoveClimateShowers();
        }
        else if (_playingAutomaticMajor) _lastMajorEndedAt = Clock.PlaybackSeconds;
        _playingAutomaticMajor = ControlMode == WeatherControlMode.Automatic &&
            CurrentProcess != _climateBreezeProcess && CurrentProcess != _legacyShowerProcess;
    }

    private void SyncRegionalClimateBlend(CompiledWeatherStage stage, bool immediate = false,
        float? transitionSeconds = null, bool enteringOpening = false)
    {
        bool hasDirectorBlend = _directorClimateWindWeight.HasValue || _directorClimateShowerWeight.HasValue;
        bool hasStageBlend = stage.RegionalClimateWindWeight >= 0f || stage.RegionalClimateShowerWeight >= 0f;
        float defaultWeight = ControlMode == WeatherControlMode.Automatic && IsFairClimateStage(stage) ? 1f : 0f;
        float wind = _directorClimateWindWeight ?? ResolveClimateWeight(stage.RegionalClimateWindWeight, defaultWeight);
        float shower = _directorClimateShowerWeight ?? ResolveClimateWeight(stage.RegionalClimateShowerWeight, defaultWeight);
        bool snapSilentDirected = ControlMode == WeatherControlMode.Directed && !hasDirectorBlend && !transitionSeconds.HasValue &&
            (!hasStageBlend || (enteringOpening && wind == 0f && shower == 0f));
        if (ControlMode == WeatherControlMode.PresetPreview || snapSilentDirected)
        {
            _climateBlend.SetImmediate(0f, 0f);
            RemoveClimateShowers();
            return;
        }
        float duration = transitionSeconds ?? (hasDirectorBlend ? _directorClimateTransitionSeconds : stage.RegionalClimateTransitionSeconds);
        float targetWind = RegionalClimateEnabled ? wind : 0f;
        float targetShower = RegionalClimateEnabled ? shower : 0f;
        _climateBlend.SetTargets(targetWind, targetShower, immediate ? 0f : duration);
        if (targetShower <= ClimateShowerCutoff || RegionalClimateShowerWeight <= ClimateShowerCutoff)
            DissipateClimateShowers();
    }

    private static float ResolveClimateWeight(float stageWeight, float defaultWeight) =>
        stageWeight == WeatherStage.AutomaticClimateWeight ? defaultWeight : stageWeight;

    private static bool IsFairClimateStage(CompiledWeatherStage stage) =>
        stage.Sea == SeaState.BlueHour && stage.Cell == WeatherCellKind.None && stage.Mammatus == MammatusScope.None;

    private double ClimateSolarHourAt(double playback)
    {
        double elapsedHours = (playback - ClimatePlaybackSeconds) / SecondsPerClimateHour;
        double hour = (Clock.Hour + elapsedHours) % IslandClock.HoursPerDay;
        return hour < 0d ? (hour + IslandClock.HoursPerDay) % IslandClock.HoursPerDay : hour;
    }

    private (double East, double South) ClimateChartPoint(Vector2 position) =>
        ((double)position.X + _voyageOrigin.X, (double)position.Y + _voyageOrigin.Y);

    private WindReading BlendRegionalClimateWind(WindReading baseline, Vector3 position)
    {
        float weight = RegionalClimateWindWeight;
        if (weight <= 0f) return baseline;
        var chart = ClimateChartPoint(CoastalLayout.Horizontal(position));
        var local = _climateField.SampleWindAt(WeatherSeed, chart.East, chart.South,
            ClimatePlaybackSeconds, IslandClock.DaySeconds, Clock.Hour, _wall);
        return baseline.BlendTo(local, weight);
    }

    private AirConditions SynopticBackgroundAir() => BlendSynopticAir(_atmosphere.Current);

    private AirConditions SynopticTargetAir() => BlendSynopticAir(TargetConditions.Reading);

    private AirConditions BlendSynopticAir(AirReading baseline)
    {
        float weight = RegionalClimateWindWeight;
        var blended = weight <= 0f || _climateField == null
            ? baseline
            : new AirReading(baseline.Wind.BlendTo(CurrentSynopticState.PrevailingWind, weight), baseline.RainRate);
        return new(EscalateAir(blended));
    }

    private bool ClimateWindVariesWithin(Vector2 center, float radiusMetres)
    {
        float weight = RegionalClimateWindWeight;
        if (weight <= 0f) return false;
        var chart = ClimateChartPoint(center);
        return _climateField.WindVariesWithin(WeatherSeed, chart.East, chart.South, radiusMetres,
            ClimatePlaybackSeconds, IslandClock.DaySeconds, Clock.Hour, weight, _wall);
    }

    private void AdvanceClimateBlend(double seconds)
    {
        if (_climateField != null) _climateBlend.Advance(seconds);
    }

    private void AdvanceClimateShowerSchedule(double seconds)
    {
        if (_climateField == null || _climateShowerWarmupPending) return;
        float weight = RegionalClimateShowerWeight;
        if (weight <= ClimateShowerCutoff)
        {
            DissipateClimateShowers();
            return;
        }
        if (seconds == 0d || (_climateShowerPollRemaining -= seconds) > 0d) return;
        _climateShowerPollRemaining = ClimateShowerPollSeconds;
        double playback = ClimatePlaybackSeconds;
        int window = _climateField.WindowIndexAt(playback, IslandClock.DaySeconds);
        if (window == _lastClimateShowerWindow || !CanLeaseClimateShower(weight)) return;
        _lastClimateShowerWindow = window;
        if (TryLeaseClimateShower(window, playback, weight, RainObserverPosition))
        {
            PublishCloudWind();
            InvalidateCloudMaps();
        }
    }

    private void QueueClimateShowerWarmup()
    {
        // Voyage restore installs the clock and the wall after the formal weather program.
        _climateOffsetSeconds = 0d;
        _climateShowerWarmupPending = _climateField != null;
    }

    private VoyageClimateShowerState CaptureClimateShowers()
    {
        if (_climateField == null) return null;
        var leases = new List<VoyageClimateShowerLease>(MaxEventStorms);
        foreach (var storm in _stormEvents)
            if (storm.IsClimateManaged) leases.Add(RequireClimateLease(storm));
        return new(_lastClimateShowerWindow, _climateOffsetSeconds, leases.ToArray());
    }

    private VoyageClimateShowerLease RequireClimateLease(StormEvent storm) =>
        _climateShowerLeases.TryGetValue(storm, out var lease) ? lease :
            throw new InvalidOperationException("An active climate shower requires a lease.");

    private void RestoreClimateShowers(VoyageClimateShowerState climate)
    {
        if (_climateField == null) return;
        RemoveClimateShowers();
        _climateShowerWarmupPending = false;
        _climateOffsetSeconds = climate.OffsetSeconds;
        _lastClimateShowerWindow = climate.LastWindowIndex;
        _climateShowerPollRemaining = ClimateShowerPollSeconds;
        foreach (var lease in climate.Leases)
        {
            if (_stormEvents.Count == MaxEventStorms) break;
            LeaseClimateShower(lease, ClimatePlaybackSeconds);
        }
        PublishEventCells();
    }

    private void RestoreClimateShowersIfPending()
    {
        if (!_climateShowerWarmupPending) return;
        _climateShowerWarmupPending = false;
        if (!WarmClimateShowers()) return;
        PublishCloudWind();
        InvalidateCloudMaps();
    }

    private bool WarmClimateShowers()
    {
        float weight = RegionalClimateShowerWeight;
        if (weight <= ClimateShowerCutoff) return false;
        double playback = ClimatePlaybackSeconds;
        double lifetime = _climateField.Profile.ShowerMaxLifetimeGameHours * SecondsPerClimateHour;
        int first = _climateField.WindowIndexAt(Math.Max(0d, playback - lifetime), IslandClock.DaySeconds);
        int current = _climateField.WindowIndexAt(playback, IslandClock.DaySeconds);
        _lastClimateShowerWindow = current;
        _climateShowerPollRemaining = ClimateShowerPollSeconds;
        var observer = RainObserverPosition;
        bool changed = false;
        for (int window = first; window < current && CanLeaseClimateShower(weight); window++)
            changed |= TryLeaseClimateShower(window, playback, weight, observer);
        return TryLeaseClimateShower(current, playback, weight, observer) || changed;
    }

    private bool CanLeaseClimateShower(float weight) =>
        _stormEvents.Count < MaxEventStorms && ClimateShowerCount < Mathf.CeilToInt(_climateField.Profile.MaxClimateShowers * weight);

    private bool TryLeaseClimateShower(int window, double playback, float weight, Vector3 observer)
    {
        if (!CanLeaseClimateShower(weight)) return false;
        foreach (var storm in _stormEvents)
            if (storm.IsClimateManaged && storm.ClimateWindowIndex == window) return false;
        var anchor = ClimateChartPoint(CoastalLayout.Horizontal(observer));
        double birth = window * _climateField.Profile.ShowerWindowGameHours * SecondsPerClimateHour;
        bool protectAurora = CloudWallActive && (Aurora.IsVisible || Clock.Daylight.SunDirection.Y < 0f);
        var candidate = _climateField.EvaluateShowerWindow(WeatherSeed, window, IslandClock.DaySeconds,
            anchor.East, anchor.South, ClimateSolarHourAt(birth), weight, _wall, protectNorthAurora: protectAurora);
        if (candidate is not { } shower || playback - shower.BirthPlaybackSeconds >= shower.LifetimeSeconds) return false;
        float peakRain = Mathf.Lerp(_climateField.Profile.ShowerMinRainMmPerHour, shower.PeakRainMillimetresPerHour, weight);
        return LeaseClimateShower(new(shower.WindowIndex, shower.Seed, shower.BirthPlaybackSeconds, shower.LifetimeSeconds,
            shower.SpawnEastMetres, shower.SpawnSouthMetres, peakRain), playback);
    }

    private bool LeaseClimateShower(VoyageClimateShowerLease lease, double playback)
    {
        var centerKm = new Vector2((float)((lease.AnchorX - _voyageOrigin.X) * WeatherKilometresPerMetre),
            (float)((lease.AnchorZ - _voyageOrigin.Y) * WeatherKilometresPerMetre));
        var air = ClimateShowerSteering(centerKm, lease.BirthPlaybackSeconds);
        var cloud = new CloudWind(air);
        cloud.SetCourse(WeatherPreset.Thundershower, air, centerKm, 0f, 0f, lease.Seed, mature: false,
            lifetime: lease.LifetimeSeconds, rainScale: lease.RainCapacity / CloudWind.ShowerRainMillimetresPerHour);
        double warmFrom = lease.BirthPlaybackSeconds;
        if (lease.DissipationStartedAt is { } fade)
        {
            WarmClimateShower(cloud, warmFrom, fade);
            cloud.BeginDissipation();
            warmFrom = fade;
        }
        WarmClimateShower(cloud, warmFrom, playback);
        if (cloud.RemainingSeconds <= 0d) return false;
        var storm = CreateEventStorm(cloud, cloud.RemainingSeconds, lease.Seed, lease.WindowIndex);
        _climateShowerLeases.Add(storm, lease);
        _stormEvents.Add(storm);
        return true;
    }

    private void WarmClimateShower(CloudWind cloud, double birth, double playback)
    {
        double age = playback - birth;
        double stepSeconds = Math.Max(FormalWarmupWindStepSeconds, age / MaximumFormalWarmupWindSlices);
        for (double elapsed = 0d; elapsed < age; elapsed += stepSeconds)
        {
            double step = Math.Min(stepSeconds, age - elapsed);
            var steering = ClimateShowerSteering(cloud.CenterKm, birth + elapsed + step);
            cloud.Advance(steering, (float)step);
        }
    }

    private AirConditions ClimateShowerSteering(Vector2 centerKm, double playback)
    {
        var chart = ClimateChartPoint(centerKm / WeatherKilometresPerMetre);
        var wind = _climateField.SampleWindAt(WeatherSeed, chart.East, chart.South,
            playback, IslandClock.DaySeconds, ClimateSolarHourAt(playback), _wall);
        return new(wind.FromDegrees, wind.Speed, 0f);
    }

    private void DissipateClimateShowers()
    {
        foreach (var storm in _stormEvents)
        {
            if (!storm.IsClimateManaged || storm.Cloud.IsDissipating) continue;
            storm.Cloud.BeginDissipation();
            storm.Remaining = Math.Min(storm.Remaining, storm.Cloud.RemainingSeconds);
            var lease = RequireClimateLease(storm) with { DissipationStartedAt = ClimatePlaybackSeconds };
            _climateShowerLeases.AddOrUpdate(storm, lease);
        }
    }

    private void RemoveClimateShowers()
    {
        _lastClimateShowerWindow = -1;
        _climateShowerPollRemaining = 0d;
        if (_stormEvents.RemoveAll(static storm => storm.IsClimateManaged) > 0) PresentDischarges();
    }

    private void SetStageSwell(OffshoreSwellState swell)
    {
        _sea.SetOffshoreSwell(swell);
        if (_climateField == null) return;
        _laggedSwellBearing = _publishedSwellBearing = SwellBearing(swell.Primary);
        _laggedSwellHeight = _publishedSwellHeight = swell.Primary.SignificantHeightMeters;
    }

    private void AdvanceClimateSwell(double seconds)
    {
        if (_climateField == null || seconds == 0d || ControlMode != WeatherControlMode.Automatic ||
            _atmosphere.OverridesWind || !IsFairClimateStage(_activeStage)) return;
        var swell = _activeStage.Swell;
        var primary = swell.Primary;
        float weight = _climateBlend.WindWeight;
        float bearing = SwellBearing(primary);
        if (weight == 0f && _laggedSwellBearing == bearing && _laggedSwellHeight == primary.SignificantHeightMeters) return;
        var wind = CurrentSynopticState.PrevailingWind;
        float targetBearing = Mathf.PosMod(bearing + BearingDelta(bearing, wind.FromDegrees) * weight, 360f);
        float targetHeight = primary.SignificantHeightMeters *
            Mathf.Max(0f, 1f + (wind.Speed - HorizontalWind.FairSpeed) * ClimateSwellHeightResponse * weight);
        float blend = (float)(1d - Math.Exp(-seconds / (ClimateSwellResponseHours * SecondsPerClimateHour)));
        _laggedSwellBearing = Mathf.PosMod(_laggedSwellBearing + BearingDelta(_laggedSwellBearing, targetBearing) * blend, 360f);
        _laggedSwellHeight = Mathf.Lerp(_laggedSwellHeight, targetHeight, blend);
        if (Mathf.Abs(BearingDelta(_publishedSwellBearing, _laggedSwellBearing)) < SwellBearingStepDegrees &&
            Mathf.Abs(_laggedSwellHeight - _publishedSwellHeight) < SwellHeightStepMeters) return;
        _sea.SetOffshoreSwell(new(SwellSource.FromBearing(_laggedSwellBearing, primary.PeakPeriodSeconds,
            _laggedSwellHeight, primary.SpreadPower), swell.Secondary));
        _publishedSwellBearing = _laggedSwellBearing;
        _publishedSwellHeight = _laggedSwellHeight;
    }

    private static float SwellBearing(SwellSource source) =>
        Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(-source.Heading.X, source.Heading.Y)), 360f);

    private static float BearingDelta(float from, float to) => (to - from + 540f) % 360f - 180f;

    private void RefreshSeaWind(AirConditions regional, Vector3 observer, AirConditions local, float seconds)
    {
        if (RegionalClimateWindWeight <= 0f)
        {
            _filteredLocalSeaWind = null;
            var regionalWind = CloudWallActive ? ApplyCloudWallWind(regional.Wind, observer).Velocity : regional.Velocity;
            if (_seaWind != regionalWind) SetSeaWind(regionalWind);
            return;
        }
        var observed = local.Velocity;
        var current = _filteredLocalSeaWind ?? _seaWind ?? observed;
        var next = current.Lerp(observed, 1f - Mathf.Exp(-seconds / LocalSeaWindResponseSeconds));
        _filteredLocalSeaWind = next;
        if (_seaWind is not { } previous || SeaWindChangeIsSignificant(previous, next)) SetSeaWind(next);
    }

    private static bool SeaWindChangeIsSignificant(Vector2 previous, Vector2 next) =>
        Mathf.Abs(previous.Length() - next.Length()) >= SeaWindSpeedStepMps ||
        (previous != Vector2.Zero && next != Vector2.Zero &&
            Mathf.Abs(Mathf.RadToDeg(previous.AngleTo(next))) >= SeaWindBearingStepDegrees);

    private void SetSeaWind(Vector2 wind)
    {
        _sea.SetAirVelocity(wind);
        _seaWind = wind;
    }
}
