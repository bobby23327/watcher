using Godot;
using System;
using System.Collections.Generic;

internal sealed class CoastalFoamRadiance
{
    private const string ReflectionInclude = "foam_reflection.gdshaderinc";
    private static readonly StringName[] Inputs =
    [
        ..CrossSea.ShaderInputs, ..SpecialSea.ShaderInputs,
        "fft_sea_field", "fft_sea_times", "fft_sea_gains", "orbital_steepness",
        "swell_shelter_field", "swell_shelter_domain", "swell_shelter_blend",
        "particle_wave_field", "particle_wave_gain", "particle_wave_times",
        "coastal_bed", "coastal_grid", "offshore_rise_m", "foam_previous", "foam_history",
        "wind_sea_detail", "shore_wave_heading", "rock_waterlines", "rock_chart", "rock_slices"
    ];
    private static readonly StringName HistoryBlend = "foam_history_blend";
    private static readonly StringName SkyFill = "sea_sky_fill";
    private static readonly StringName SunIrradiance = "sea_scatter_irradiance";
    private static readonly StringName WorldFromCoast = "foam_world_from_coast";
    private readonly Dictionary<StringName, Variant> _snapshot = new();
    private readonly HashSet<ShaderMaterial> _materials = new();

    internal void Add(ShaderMaterial receiver)
    {
        if (!receiver.Shader.Code.Contains(ReflectionInclude, StringComparison.Ordinal) || !_materials.Add(receiver)) return;
        foreach (var (key, value) in _snapshot) receiver.SetShaderParameter(key, value);
    }

    internal void Remove(ShaderMaterial receiver) => _materials.Remove(receiver);

    internal void Publish(ShaderMaterial water)
    {
        if (_materials.Count == 0) return;
        foreach (var key in Inputs) Set(key, water.GetShaderParameter(key));
    }

    internal void Interpolate(float blend) => Set(HistoryBlend, blend);

    internal void SetFrame(Transform3D transform) => Set(WorldFromCoast, transform);

    internal void UpdateIllumination(ShaderMaterial water)
    {
        if (_materials.Count == 0) return;
        Set(SkyFill, water.GetShaderParameter(SkyFill));
        Set(SunIrradiance, water.GetShaderParameter(SunIrradiance));
        Set("u_TideLevel", water.GetShaderParameter("u_TideLevel"));
        Set("rock_lap_activity", water.GetShaderParameter("rock_lap_activity"));
    }

    private void Set(StringName key, Variant value)
    {
        if (_snapshot.TryGetValue(key, out Variant previous) && previous.Equals(value)) return;
        _snapshot[key] = value;
        foreach (var material in _materials) material.SetShaderParameter(key, value);
    }
}
