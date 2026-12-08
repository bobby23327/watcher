using Godot;
using System;

internal sealed class WindRibbonSurface
{
    private static readonly StringName[] Textures =
        ["coastal_bed", "fft_sea_field", "swell_shelter_field", "particle_wave_field"];
    private static readonly StringName Backwash = "shore_backwash";
    private static readonly StringName OceanBound = "ribbon_ocean_bound";
    private static readonly StringName[] SurfaceState =
    [
        ..CrossSea.ShaderInputs,
        "coast_from_world", "coastal_grid", "wave_clock", "offshore_rise_m", "voyage_open_water", "orbital_steepness",
        "fft_snapshot_timing", "fft_sea_gains", "fft_domain_m", "fft_detail_scale_m", "fft_detail_rms_m", "fft_swell_peak_m",
        "voyage_grid_center", "swell_grid_half_intervals", "swell_grid_removed_intervals", "swell_grid_cell_m", "swell_grid_hill_rings",
        "swell_shelter_domain", "swell_shelter_blend", "particle_wave_times", "particle_wave_gain",
        "u_TideLevel", "shore_backwash_grid", "shore_backwash_blend"
    ];

    private readonly ShaderMaterial _ocean;
    private readonly ShaderMaterial _ribbons;
    private readonly Variant[] _published = new Variant[SurfaceState.Length];
    private bool _initialized;

    public WindRibbonSurface(ShaderMaterial ocean, ShaderMaterial ribbons)
    {
        ArgumentNullException.ThrowIfNull(ocean);
        ArgumentNullException.ThrowIfNull(ribbons);
        _ocean = ocean;
        _ribbons = ribbons;
        foreach (StringName name in Textures)
        {
            using var value = ocean.GetShaderParameter(name);
            if (value.AsGodotObject() is not Texture2D texture)
                throw new ArgumentException($"Wind ribbons require the ocean texture {name}.", nameof(ocean));
            ribbons.SetShaderParameter(name, texture);
        }
        using var backwash = ocean.GetShaderParameter(Backwash);
        ribbons.SetShaderParameter(Backwash, backwash);
        Sync();
        ribbons.SetShaderParameter(OceanBound, true);
    }

    public void Sync()
    {
        for (int i = 0; i < SurfaceState.Length; i++)
        {
            var name = SurfaceState[i];
            var value = _ocean.GetShaderParameter(name);
            if (_initialized && ShaderUniformValue.Same(_published[i], value))
            {
                value.Dispose();
                continue;
            }
            _published[i].Dispose();
            _published[i] = value;
            _ribbons.SetShaderParameter(name, value);
        }
        _initialized = true;
    }

    internal void ClearHistory()
    {
        foreach (var value in _published) value.Dispose();
        Array.Clear(_published);
        _initialized = false;
    }
}
