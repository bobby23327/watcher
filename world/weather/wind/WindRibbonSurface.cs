using Godot;
using System;

internal sealed class WindRibbonSurface
{
    private static readonly StringName[] Textures =
        ["coastal_bed", "fft_sea_field", "swell_shelter_field", "particle_wave_field"];
    private static readonly StringName[] SurfaceState =
    [
        ..CrossSea.ShaderInputs, ..SpecialSea.ShaderInputs,
        "coast_from_world", "coastal_grid", "wave_clock", "offshore_rise_m", "orbital_steepness",
        "fft_snapshot_timing", "fft_sea_gains", "fft_domain_m", "fft_detail_scale_m", "fft_detail_rms_m", "fft_swell_peak_m",
        "voyage_grid_center", "swell_grid_half_intervals", "swell_grid_removed_intervals", "swell_grid_cell_m", "swell_grid_hill_rings",
        "swell_shelter_domain", "swell_shelter_blend", "particle_wave_times", "particle_wave_gain",
        "u_TideLevel", "shore_backwash_grid", "shore_backwash_blend"
    ];

    private readonly ShaderMaterial _ocean;
    private readonly ShaderMaterial _ribbons;

    public WindRibbonSurface(ShaderMaterial ocean, ShaderMaterial ribbons)
    {
        ArgumentNullException.ThrowIfNull(ocean);
        ArgumentNullException.ThrowIfNull(ribbons);
        _ocean = ocean;
        _ribbons = ribbons;
        foreach (StringName name in Textures)
        {
            if (ocean.GetShaderParameter(name).AsGodotObject() is not Texture2D texture)
                throw new ArgumentException($"Wind ribbons require the ocean texture {name}.", nameof(ocean));
            ribbons.SetShaderParameter(name, texture);
        }
        ribbons.SetShaderParameter("shore_backwash", ocean.GetShaderParameter("shore_backwash"));
        Sync();
        ribbons.SetShaderParameter("ribbon_ocean_bound", true);
    }

    public void Sync()
    {
        foreach (StringName name in SurfaceState)
            _ribbons.SetShaderParameter(name, _ocean.GetShaderParameter(name));
    }
}
