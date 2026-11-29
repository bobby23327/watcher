using Godot;
using System;

public partial class Ocean
{
    public bool CanInjectTemporaryHill =>
        _hillSystem != null && _hillSystem.ActiveEventCount(_waveClock) < OceanHillSystem.MaximumLocalEvents;

    public int InjectTemporaryHill(Vector2 worldXz, OceanHillArchetype archetype, float lifetimeSeconds)
    {
        if (!worldXz.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldXz));
        if (_hillSystem == null) throw new InvalidOperationException("Temporary hills require a configured ocean hill field.");
        var chart = HillChartPosition(ToCoastXZ(worldXz));
        int id = _hillSystem.InjectTemporary(chart, archetype, _waveClock, lifetimeSeconds);
        RefreshHillEvents();
        return id;
    }

    internal VoyageHillState CaptureVoyageHills()
    {
        if (_hillSystem == null) return null;
        var events = _hillSystem.CaptureEvents(_waveClock);
        var swell = _oceanFft.CaptureVoyageHillSwell();
        if (events.Length == 0 && !_hillConfigOverridden && swell == null) return null;
        var settings = _hillConfigOverridden ? VoyageHillSettings.From(HillConfig, _hillSystem.CapturePhase(_waveClock)) : null;
        return new(settings, Array.ConvertAll(events, VoyageHillEvent.From), swell);
    }

    internal void RestoreVoyageHills(VoyageHillState saved)
    {
        saved?.Validate(_waveClock);
        if (saved?.Settings is { } settings) ApplyHillConfig(settings.ToConfig());
        else if (_hillConfigOverridden) RestoreSceneHillConfig();
        if (_hillSystem == null)
        {
            if (saved != null) throw new InvalidOperationException("The saved voyage requires a configured ocean hill field.");
            return;
        }
        // Legacy voyages and unedited profiles start both motion clocks at the scene's zero epoch.
        var phase = saved?.Settings?.Phase ?? new((double)_waveClock * HillConfig.DriftSpeedScale,
            (double)_waveClock * HillConfig.BreathSpeedScale);
        _hillSystem.RestorePhase(phase, _waveClock);
        _hillSystem.RestoreEvents(saved?.ToEvents() ?? Array.Empty<OceanHillEvent>(), _waveClock);
        _oceanFft.RestoreVoyageHillSwell(saved?.Swell);
        RefreshHillEvents();
    }

    private void RefreshHillEvents()
    {
        _shoreQueryVersion++;
        RefreshHills(true);
    }
}
