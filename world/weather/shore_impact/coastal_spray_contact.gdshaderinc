#include "res://world/weather/fft_sampling.gdshaderinc"
#include "res://world/weather/shore_backwash.gdshaderinc"
#include "res://world/weather/wave_particles.gdshaderinc"
#include "res://world/weather/shore_impact/rock_waterline.gdshaderinc"

uniform float impact_clock;
uniform float offshore_rise_m = 0.0;
uniform float u_TideLevel = 0.0;
uniform float orbital_steepness = 0.0;

const vec2 SHORE_SOFT_CONTACT_M = vec2(0.02, 0.62);
const float ROCK_SECTION_BLEND = 0.85;

vec3 spray_orbit(vec2 p) {
    float t = clamp((impact_clock - fft_sea_times.x) / max(0.001, fft_sea_times.y - fft_sea_times.x), 0.0, 1.0);
    vec2 uv = (p - swell_shelter_domain.xy) * swell_shelter_domain.zw;
    float exposure = 1.0;
    if (swell_shelter_domain.z > 0.0 && all(equal(uv, clamp(uv, vec2(0.0), vec2(1.0))))) exposure = swell_transmission(uv);
    vec3 long_wave = fft_interpolated_field(fft_tile_uv(p, FFT_DOMAIN_M.x, 0.0), t) * exposure * fft_sea_gains.x;
    vec3 wind_wave = fft_interpolated_field(fft_tile_uv(p, FFT_DOMAIN_M.y, FFT_TILE_ROWS), t) * fft_sea_gains.y;
    return special_sea_orbit(p, impact_clock, long_wave + wind_wave + cross_sea_displacement(p));
}

float spray_water_height(vec2 p) {
    vec3 orbit = spray_orbit(p);
    if (orbital_steepness > 0.0) orbit = spray_orbit(p - orbital_steepness * orbit.xz);
    float incident_y = u_TideLevel + offshore_rise_m * coastal_bed_sample(p).b + orbit.y + particle_wave_surface(p, impact_clock).x;
    return shore_backwash_height(p, incident_y);
}

float rock_section_weight(vec3 coast) {
    vec2 uv = (coast.xz - rock_chart.xy) * rock_chart.zw;
    if (rock_chart.z <= 0.0 || any(notEqual(uv, clamp(uv, vec2(0.0), vec2(1.0))))) return 0.0;
    vec3 size = vec3(textureSize(rock_waterlines, 0));
    float layer = (coast.y - rock_slices.x) * rock_slices.y;
    vec2 interior = min(uv, 1.0 - uv) * size.xy;
    float boundary = min(min(interior.x, interior.y), min(layer, size.z - 1.0 - layer));
    return smoothstep(0.0, ROCK_SECTION_BLEND, boundary);
}

float spray_land_gap(vec3 coast) {
    float weight = rock_section_weight(coast);
    if (weight >= 1.0) return rock_section(coast.xz, coast.y).x;
    vec2 uv = survey_uv(coast.xz, textureSize(coastal_bed, 0));
    float height_gap = ROCK_DISTANCE_BAND_M;
    if (coastal_grid.x > 0.0 && !outside_coastal_survey(uv))
        height_gap = clamp(coast.y - coastal_bed_sample(coast.xz).a, -ROCK_DISTANCE_BAND_M, ROCK_DISTANCE_BAND_M);
    if (weight <= 0.0) return height_gap;
    return mix(height_gap, rock_section(coast.xz, coast.y).x, weight);
}
