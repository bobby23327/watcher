using Godot;
using System;
using Watcher.Domain.Weather;

public partial class Weather
{
    private readonly record struct DischargeSlot(
        StormDischarges Source,
        WeatherPreset Preset,
        float Charge,
        Vector2 CenterKm,
        Vector2? ShelfTravel,
        float FrequencyScale);

    private const float ReducedStormFlashGain = 0.18f;
    private const float WallFrequencyRampDistanceMeters = 6000f;
    private const float DefaultMaxLightningFrequencyMultiplier = StormEscalationProfile.DefaultPeakLightningFrequencyMultiplier;
    private StormDischarges _wallDischarges, _visibleDischarge, _announcedDischarge;
    private readonly DischargeSlot[] _dischargeSlots = new DischargeSlot[MaxEventStorms + 2];
    private readonly StormDischarges[] _newStrikes = new StormDischarges[MaxEventStorms + 2];
    private readonly Vector4[] _secondaryFlashes = new Vector4[MaxEventStorms + 1];
    private readonly float[] _secondaryEnergy = new float[MaxEventStorms + 1];
    private int _stationStrikeNumber, _startedStrikes, _publishedFlashCount, _dischargeCursor;
    private double _strikeCooldownRemaining;
    private object _lightningWall;
    private bool _reduceFlashes;
    internal float StormFlashGain => _reduceFlashes ? ReducedStormFlashGain : 1f;
    internal float CurrentLightningFrequencyScale => CurrentLightningFrequencyMultiplier();
    internal double StrikeCooldownRemaining => _strikeCooldownRemaining;

    internal void SetReducedFlashes(bool reduced)
    {
        if (_reduceFlashes == reduced) return;
        _reduceFlashes = reduced;
        PresentDischarges();
        _air.InvalidateCloudHistory();
        _skyReflection.InvalidateFlashLighting();
    }

    private StormDischarges CreateDischarges() =>
        new(() => GlobalTransform, _sea.MeanDepthAt, _sea.SampleHeight, () => ++_stationStrikeNumber);

    private void ResetDischargeCoordination()
    {
        _strikeCooldownRemaining = 0d;
        _dischargeCursor = 0;
    }

    private void UpdateLightning(float delta, float frameSeconds)
    {
        _startedStrikes = 0;
        SyncCloudWallDischarges();
        int slotCount = CollectDischargeSlots();
        if (delta > 0f)
        {
            _strikeCooldownRemaining = Math.Max(0d, _strikeCooldownRemaining - delta);
            AdvanceDischargeSlots(slotCount, delta, frameSeconds);
        }
        PresentDischarges();
        NotifyStartedStrikes();
    }

    private void SyncCloudWallDischarges()
    {
        bool wall = CloudWallActive;
        if (ReferenceEquals(_lightningWall, _wall)) return;
        if (wall) _wallDischarges.Reseed(_wall.Seed ^ 0x51C07);
        else _wallDischarges.Reset();
        _lightningWall = _wall;
    }

    private int CollectDischargeSlots()
    {
        float frequency = CurrentLightningFrequencyMultiplier();
        int count = 0;
        var (background, energy, backgroundScale) = ResolveBackgroundDischarge(frequency);
        _dischargeSlots[count++] = new(_lightning, background, energy, _cloudWind.CenterKm, null, backgroundScale);
        foreach (var storm in _stormEvents)
            _dischargeSlots[count++] = new(storm.Discharges, storm.Cloud.Preset, storm.Cloud.CellEnergy,
                storm.Cloud.CenterKm, null, frequency);
        bool wall = CloudWallActive;
        if (wall || _wallDischarges.ClearingGain > 0f)
            _dischargeSlots[count++] = new(_wallDischarges, WeatherPreset.Squall, CloudWallStrength,
                wall ? CloudWallLightningCenterKm(RainObserverPosition) : Vector2.Zero,
                wall ? new Vector2(_wall.East, _wall.South) : null, frequency);
        return count;
    }

    private (WeatherPreset Preset, float Energy, float FrequencyScale) ResolveBackgroundDischarge(float stationFrequency)
    {
        if (_cloudWind.HasCell && !_stageCellPending)
            return (_cloudWind.Preset, _cloudWind.CellEnergy, stationFrequency);
        var preset = CurrentWeather.ToPreset();
        if (preset == WeatherPreset.Squall)
            return (WeatherPreset.Squall, Mathf.Lerp(0.7f, 1f, _weatherBlend.X), stationFrequency);
        float escalated = EscalatedBackgroundLightningWeight;
        if (escalated <= 0f) return (preset, 0f, stationFrequency);
        float scale = stationFrequency * Mathf.Lerp(EscalatedSquallLightningMinScale, 1f, escalated);
        return (WeatherPreset.Squall, Mathf.Lerp(0.75f, 1f, escalated), scale);
    }

    private void AdvanceDischargeSlots(int slotCount, float delta, float frameSeconds)
    {
        int selected = -1;
        double longestWait = -1d;
        for (int offset = 0; offset < slotCount; offset++)
        {
            int index = (_dischargeCursor + offset) % slotCount;
            var slot = _dischargeSlots[index];
            var readiness = slot.Source.StepTimer(delta, frameSeconds, slot.Preset, slot.Charge, slot.ShelfTravel, slot.FrequencyScale);
            if (readiness == StormDischarges.Readiness.OpeningReady)
            {
                TriggerSlot(slot);
                continue;
            }
            if (readiness == StormDischarges.Readiness.Ready && _strikeCooldownRemaining <= 0d
                && slot.Source.CooldownWait > longestWait)
            {
                selected = index;
                longestWait = slot.Source.CooldownWait;
            }
        }
        if (selected >= 0 && _strikeCooldownRemaining <= 0d)
        {
            TriggerSlot(_dischargeSlots[selected]);
            _dischargeCursor = (selected + 1) % slotCount;
        }
        for (int i = 0; i < slotCount; i++)
        {
            var slot = _dischargeSlots[i];
            slot.Source.UpdateForecast(slot.Preset, slot.Charge, slot.CenterKm, slot.ShelfTravel,
                slot.FrequencyScale, _strikeCooldownRemaining);
        }
    }

    private void TriggerSlot(in DischargeSlot slot)
    {
        slot.Source.TriggerStrike(slot.Preset, slot.Charge, slot.CenterKm, slot.ShelfTravel);
        _strikeCooldownRemaining = StormDischarges.InterStrikeCooldownSeconds;
        _newStrikes[_startedStrikes++] = slot.Source;
    }

    private float CurrentLightningFrequencyMultiplier()
    {
        float cap = _escalation != null
            ? Mathf.Max(DefaultMaxLightningFrequencyMultiplier, _escalation.PeakLightningFrequencyMultiplier)
            : DefaultMaxLightningFrequencyMultiplier;
        float escalation = EscalatedLightningFrequencyMultiplier;
        float wallBoost = CloudWallFrequencyMultiplier(cap);
        return Mathf.Clamp(Mathf.Max(escalation, wallBoost), 1f, cap);
    }

    private float CloudWallFrequencyMultiplier(float peakMultiplier)
    {
        if (!CloudWallActive || CloudWallStrength < StormDischarges.ShelfChargeThreshold) return 1f;
        float distance = CloudWallDistanceAt(RainObserverPosition);
        float proximity = 1f - Mathf.Clamp(distance / WallFrequencyRampDistanceMeters, 0f, 1f);
        float maturity = Mathf.SmoothStep(StormDischarges.ShelfChargeThreshold, 1f, CloudWallStrength);
        return Mathf.Lerp(1f, peakMultiplier, Mathf.SmoothStep(0f, 1f, proximity) * maturity);
    }

    private void NotifyStartedStrikes()
    {
        try
        {
            for (int i = 0; i < _startedStrikes; i++)
            {
                _announcedDischarge = _newStrikes[i];
                var strike = _announcedDischarge.Strike;
                LightningDischarged?.Invoke(strike.SoundOrigin, strike.Number);
            }
        }
        finally
        {
            _announcedDischarge = null;
            Array.Clear(_newStrikes, 0, _startedStrikes);
        }
    }

    private void PresentDischarges()
    {
        var eye = RainObserverPosition;
        var selected = _lightning;
        float strongest = FlashWeight(selected, eye);
        foreach (var storm in _stormEvents) ConsiderDischarge(storm.Discharges, eye, ref selected, ref strongest);
        ConsiderDischarge(_wallDischarges, eye, ref selected, ref strongest);
        _visibleDischarge = selected;
        _air.IlluminateDischarge(selected.Strike, selected.Pulse.Fade(StormFlashGain));
        PublishConcurrentFlashes(selected);
    }

    private static float FlashWeight(StormDischarges source, Vector3 eye)
    {
        if (!source.HasActiveStrike && source.ClearingGain <= 0) return source.Corona;
        float gain = 0.01f + Mathf.Max(source.Pulse.Cloud, source.Pulse.Core);
        const float lightRange = 2500f;
        return 1f + gain / (1f + source.Strike.Cloud.DistanceSquaredTo(eye) / (lightRange * lightRange));
    }

    private static void ConsiderDischarge(StormDischarges source, Vector3 eye, ref StormDischarges selected, ref float strongest)
    {
        float weight = FlashWeight(source, eye);
        if (weight > strongest) { selected = source; strongest = weight; }
    }

    private void PublishConcurrentFlashes(StormDischarges selected)
    {
        int count = 0;
        bool changed = StoreSecondary(_lightning, selected, ref count);
        changed |= StoreSecondary(_wallDischarges, selected, ref count);
        foreach (var storm in _stormEvents) changed |= StoreSecondary(storm.Discharges, selected, ref count);
        if (count == _publishedFlashCount && !changed) return;
        if (count != _publishedFlashCount) _air.Clouds.SetShaderParameter("storm_flash_count", count);
        _publishedFlashCount = count;
        if (count > 0)
        {
            _air.Clouds.SetShaderParameter("storm_flash_sources", _secondaryFlashes);
            _air.Clouds.SetShaderParameter("storm_flash_energy", _secondaryEnergy);
        }
        _skyReflection.RequestTransientRefresh();
    }

    private bool StoreSecondary(StormDischarges source, StormDischarges selected, ref int count)
    {
        if (source == selected || source.Pulse.Cloud <= 0f) return false;
        var strike = source.Strike;
        Vector3 light = strike.Cloud.Lerp(strike.End, source.Pulse.CloudTravel) * WeatherKilometresPerMetre;
        var location = new Vector4(light.X, light.Y, light.Z, strike.CloudRadiusKm);
        float energy = source.Pulse.Cloud * StormFlashGain;
        bool changed = _secondaryFlashes[count] != location || _secondaryEnergy[count] != energy;
        _secondaryFlashes[count] = location;
        _secondaryEnergy[count++] = energy;
        return changed;
    }
}
