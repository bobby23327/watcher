#include "rain_bands.gdshaderinc"
#include "res://world/weather/rain_field/rain_field.gdshaderinc"

uniform float downpour : hint_range(0.0, 1.0) = 0.0;
uniform float shower_base_m = 0.0;
uniform vec2 shower_centre_m;
uniform vec2 shower_radii_m;
uniform int shower_neighbor_count = 0;
uniform vec4 shower_neighbors[4];

float local_rain(vec3 world) {
    if (rain_field_enabled) return rain_field_rate(world) * 0.01;
    if (shower_base_m == 0.0) return downpour;
    vec2 centre = shower_centre_m + rain_slope * (shower_base_m - max(world.y, 0.0));
    float radial = length(world.xz - centre);
    float rain = downpour * (1.0 - smoothstep(shower_radii_m.x, shower_radii_m.y, radial));
    vec2 footprint = world.xz - rain_slope * (shower_base_m - max(world.y, 0.0));
    for (int i = 0; i < shower_neighbor_count; i++) {
        vec4 shower = shower_neighbors[i];
        float reach = length(footprint - shower.xy);
        rain = max(rain, shower.z * (1.0 - smoothstep(shower_radii_m.x, shower_radii_m.y, reach)));
    }
    return rain * (1.0 - step(shower_base_m, world.y));
}

float squall_sheet(vec3 world, float rain) {
    float speed = length(rain_slope) * 14.0;
    float gale = smoothstep(14.0, 20.0, speed) * smoothstep(0.30, 0.60, rain);
    if (gale <= 0.0) return 0.0;
    vec2 axis = normalize(rain_slope);
    vec2 foot = world.xz + rain_slope * world.y * 0.24 - band_drift;
    float crosswind = dot(foot, vec2(-axis.y, axis.x));
    float warp = 7.0 * sin(crosswind * 0.070 + world.y * 0.093)
        + 11.0 * (textureLod(rain_noise, foot * 0.013, 0.0).r - 0.5);
    float along = dot(foot, axis) + warp;
    vec3 phase = along / vec3(67.0, 93.0, 137.0) + vec3(0.16, 0.48, 0.83);
    vec3 folded = abs(fract(phase + 0.5) - 0.5);
    vec3 density = 1.0 - smoothstep(vec3(0.025), vec3(0.17, 0.11, 0.08), folded);
    return gale * max(density.x, max(density.y * 0.86, density.z * 0.70));
}
