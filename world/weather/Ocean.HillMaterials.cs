using Godot;
using System;

public partial class Ocean
{
    private static class HillUniform
    {
        internal static readonly StringName Active = "hill_surface_active", Field = "ocean_hill_field";
        internal static readonly StringName Axes = "hill_chart_axes", Offset = "hill_chart_offset";
        internal static readonly StringName Layer = "ocean_hill_layer", Rate = "ocean_hill_tick_rate", Strength = "hill_strength";
        internal static readonly StringName StrengthRate = "hill_strength_rate";
        internal static readonly StringName Wave = "hill_wave_controls", Optical = "hill_optical_controls";
        internal static readonly StringName Mode = "hill_view_mode", Interval = "hill_contour_interval";
        internal static readonly StringName Fade = "hill_coastal_fade", Bound = "hill_displacement_bound";
        internal static readonly StringName ShoreBudget = "hill_shore_budget";
    }

    internal static readonly string[] HillShaderInputs = [
        "hill_surface_active", "ocean_hill_field", "hill_chart_axes", "hill_chart_offset", "ocean_hill_layer",
        "ocean_hill_tick_rate", "hill_strength", "hill_strength_rate", "hill_wave_controls", "hill_optical_controls", "hill_view_mode",
        "hill_contour_interval", "hill_coastal_fade", "hill_shore_budget", "hill_displacement_bound", "ocean_hill_event_count",
        "ocean_hill_events", "ocean_hill_event_warp", ..OceanHillCoast.ShaderInputs, ..VoyageOffshoreRiseCoast.ShaderInputs];

    private float _hillLayer = -1f;
    private bool _hillPublishedActive;
    private int _hillPreviousSlot = -1;
    private Vector2 _hillBound;

    internal void BindHillMaterial(ShaderMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        if (_hillMaterials.Contains(material)) return;
        _hillMaterials.Add(material);
        if (_hillCoast != null) BindHillSettings(material);
        else BindHillFrame(material);
        BindOffshoreRiseToMaterial(material);
        if (_voyageObstacleWater != null) BindVoyageObstacleWater(material);
        BindWhirlpoolsToMaterial(material);
        BindRogueWavesToMaterial(material);
        if (_ringWaveCount > 0) BindRingWavesToMaterial(material);
    }

    private void BindHillFrame(ShaderMaterial material)
    {
        material.SetShaderParameter(HillUniform.Axes, _hillChartAxes);
        material.SetShaderParameter(HillUniform.Offset, _hillChartOffset);
    }

    private void BindHillSettings(ShaderMaterial material)
    {
        var c = _hillConfig;
        material.SetShaderParameter(HillUniform.Wave, new Vector4(c.WaveAmpScale, c.WaveSteepness, c.WaveFreqScale, c.CrestCouplingStrength));
        material.SetShaderParameter(HillUniform.Optical, new Vector4(c.NormalProjectionMix, c.FoamThreshold, c.SssIntensity, c.StylizedBanding));
        material.SetShaderParameter(HillUniform.Mode, (int)c.ViewMode);
        material.SetShaderParameter(HillUniform.Interval, c.ContourInterval);
        material.SetShaderParameter(HillUniform.Fade, c.CoastalFadeRadius);
        material.SetShaderParameter(HillUniform.ShoreBudget, _hillShoreBudget);
        BindHillFrame(material);
        material.SetShaderParameter(HillUniform.Bound, _hillBound);
        material.SetShaderParameter(HillUniform.Active, HillSurfaceActive);
        material.SetShaderParameter(HillUniform.Strength, _hillStrength);
        material.SetShaderParameter(HillUniform.StrengthRate, _hillStrengthRate);
        material.SetShaderParameter(HillUniform.Layer, _hillLayer);
        material.SetShaderParameter(HillUniform.Rate, _hillPreviousSlot == 0 ? 12f : -12f);
        if (_hillGpu != null)
        {
            material.SetShaderParameter(HillUniform.Field, _hillGpu.Field);
            _hillGpu.BindEvents(material);
        }
        _hillCoast.Bind(material);
    }

    private void RefreshHillFrame()
    {
        var offset = _voyageEnabled ? Xz(_pose.Origin) + _voyageOrigin : Vector2.Zero;
        var axes = _voyageEnabled ? new Vector4(_pose.Basis.X.X, _pose.Basis.Z.X, _pose.Basis.X.Z, _pose.Basis.Z.Z)
            : new Vector4(1f, 0f, 0f, 1f);
        if (offset == _hillChartOffset && axes == _hillChartAxes) return;
        _hillChartOffset = offset;
        _hillChartAxes = axes;
        foreach (var material in _hillMaterials)
        {
            if (!IsInstanceValid(material)) continue;
            BindHillFrame(material);
        }
        _shoreQueryVersion++;
    }

    private void RefreshHills() => RefreshHills(false);

    private void RefreshHills(bool force, float? waveSeconds = null)
    {
        if (_hillSystem == null) return;
        RefreshHillFrame();
        var previousStrength = _hillStrength;
        var previousRate = _hillStrengthRate;
        _hillStrength = HillSeaStrength;
        if (waveSeconds is float elapsed)
            _hillStrengthRate = elapsed > 0f ? (_hillStrength - previousStrength) / elapsed : 0f;
        else if (force) _hillStrengthRate = 0f;
        bool active = HillSurfaceActive;
        var previousSlot = _hillPreviousSlot;
        var previousLayer = _hillLayer;
        if (active || force) PublishHillSnapshots();
        bool boundChanged = UpdateHillBounds();
        bool shoreChanged = UpdateShoreBudget();
        bool stateChanged = previousStrength != _hillStrength || previousRate != _hillStrengthRate || _hillPublishedActive != active || shoreChanged;
        _hillPublishedActive = active;
        if (!force && !boundChanged && !stateChanged && previousLayer == _hillLayer && previousSlot == _hillPreviousSlot) return;
        _shoreQueryVersion++;
        for (int i = _hillMaterials.Count - 1; i >= 0; i--)
        {
            var material = _hillMaterials[i];
            if (!IsInstanceValid(material)) { _hillMaterials.RemoveAt(i); continue; }
            if (force) BindHillSettings(material);
            else PublishHillChanges(material, stateChanged, boundChanged, previousSlot, previousLayer);
        }
    }

    private void PublishHillChanges(ShaderMaterial material, bool stateChanged, bool boundChanged, int oldSlot, float oldLayer)
    {
        _hillGpu?.BindEvents(material);
        if (stateChanged)
        {
            material.SetShaderParameter(HillUniform.Active, _hillPublishedActive);
            material.SetShaderParameter(HillUniform.Strength, _hillStrength);
            material.SetShaderParameter(HillUniform.StrengthRate, _hillStrengthRate);
            material.SetShaderParameter(HillUniform.ShoreBudget, _hillShoreBudget);
        }
        if (boundChanged) material.SetShaderParameter(HillUniform.Bound, _hillBound);
        if (oldLayer != _hillLayer) material.SetShaderParameter(HillUniform.Layer, _hillLayer);
        if (oldSlot != _hillPreviousSlot)
            material.SetShaderParameter(HillUniform.Rate, _hillPreviousSlot == 0 ? 12f : -12f);
    }

    private void PublishHillSnapshots()
    {
        _hillSystem.Update(_waveClock);
        _hillPreviousSlot = _hillSystem.Previous.Tick & 1;
        _hillLayer = OceanHillGpu.Layer(_hillSystem.Blend, _hillPreviousSlot);
        if (_hillGpu == null || !HillSurfaceActive) return;
        _hillGpu.Publish(_hillPreviousSlot, _hillSystem.Previous);
        _hillGpu.Publish(1 - _hillPreviousSlot, _hillSystem.Next);
    }

    private bool UpdateHillBounds()
    {
        // Include modulated FFT orbits as well as the macro height and the lateral normal projection.
        float wave = _oceanFft.PublishedDisplacementBound().Length();
        var c = _hillConfig;
        float crestGain = 1f + c.CrestCouplingStrength;
        float amplitude = c.WaveAmpScale * crestGain;
        var bound = HillSurfaceActive ? new Vector2(Mathf.Ceil(_hillSystem.MaximumAbsoluteHeight * _hillStrength + wave * amplitude),
            Mathf.Ceil(wave * amplitude * (c.NormalProjectionMix + c.WaveSteepness * crestGain))) : Vector2.Zero;
        if (bound == _hillBound) return false;
        _hillBound = bound;
        RefreshCombinedCullingBounds();
        return true;
    }

    private bool UpdateShoreBudget()
    {
        float steepest = _hillConfig.MaximumSlope;
        // Only the exact full-water shortcut uses this conservative reach; it never moves a shoreline.
        float reach = _hillConfig.CoastalFadeRadius + _hillSystem.MaximumAbsoluteHeight / (steepest * OceanHillCoast.PropagationSlopeGain);
        var next = new Vector3(_hillStrength * steepest, steepest, 16f * Mathf.Ceil(reach / 16f));
        if (next == _hillShoreBudget) return false;
        _hillShoreBudget = next;
        return true;
    }

    internal void SetHillGpuTiming(bool enabled)
    {
        if (_hillGpu != null) _hillGpu.CaptureTimings = enabled;
    }
}
