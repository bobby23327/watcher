using Godot;
using System;

public partial class Weather
{
    private const float ReducedStormFlashGain = 0.18f;
    private StormDischarges _wallDischarges, _visibleDischarge, _announcedDischarge;
    private readonly StormDischarges[] _newStrikes = new StormDischarges[MaxEventStorms + 2];
    private readonly Vector4[] _secondaryFlashes = new Vector4[MaxEventStorms + 1];
    private readonly float[] _secondaryEnergy = new float[MaxEventStorms + 1];
    private int _stationStrikeNumber, _startedStrikes, _publishedFlashCount;
    private object _lightningWall;
    private bool _reduceFlashes;
    internal float StormFlashGain => _reduceFlashes ? ReducedStormFlashGain : 1f;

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

    private void UpdateLightning(float delta, float frameSeconds)
    {
        _startedStrikes = 0;
        bool hasCurrentCell = _cloudWind.HasCell && !_stageCellPending;
        var background = hasCurrentCell ? _cloudWind.Preset : CurrentWeather.ToPreset();
        float energy = hasCurrentCell ? _cloudWind.CellEnergy :
            background == WeatherPreset.Squall ? Mathf.Lerp(0.7f, 1f, _weatherBlend.X) : 0f;
        AdvanceDischarge(_lightning, delta, frameSeconds, background, energy, _cloudWind.CenterKm);
        foreach (var storm in _stormEvents)
            AdvanceDischarge(storm.Discharges, delta, frameSeconds, storm.Cloud.Preset, storm.Cloud.CellEnergy, storm.Cloud.CenterKm);
        bool wall = CloudWallActive;
        if (!ReferenceEquals(_lightningWall, _wall))
        {
            if (wall) _wallDischarges.Reseed(_wall.Seed ^ 0x51C07);
            else _wallDischarges.Reset();
            _lightningWall = _wall;
        }
        if (wall || _wallDischarges.ClearingGain > 0)
            AdvanceDischarge(_wallDischarges, delta, frameSeconds, WeatherPreset.Squall, CloudWallStrength,
                wall ? CloudWallLightningCenterKm(RainObserverPosition) : Vector2.Zero, wall ? new Vector2(_wall.East, _wall.South) : null);
        PresentDischarges();
        NotifyStartedStrikes();
    }

    private void AdvanceDischarge(StormDischarges source, float delta, float frameSeconds, WeatherPreset preset,
        float charge, Vector2 centerKm, Vector2? shelfTravel = null)
    {
        if (source.Advance(delta, frameSeconds, preset, charge, centerKm, shelfTravel)) _newStrikes[_startedStrikes++] = source;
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
        _skyReflection.Invalidate();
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
