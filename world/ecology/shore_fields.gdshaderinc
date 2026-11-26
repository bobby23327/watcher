#ifndef COASTAL_HABITAT_FIELDS
#define COASTAL_HABITAT_FIELDS
uniform sampler2D habitat_climate : repeat_disable, filter_linear;
uniform sampler2D habitat_ground : repeat_disable, filter_linear;
#ifndef HABITAT_DATUM
#include "res://world/ecology/station/datum.gdshaderinc"
#endif
const float SHELTER_DOMAIN_M = 512.0;
const float SIGNED_SHORE_RANGE_M = 24.0;

vec4 coast_climate(vec2 p) {
    return texture(habitat_climate, p / SHELTER_DOMAIN_M + 0.5);
}
vec4 coast_deposits(vec2 p) {
    vec2 uv = (p - habitat_ground_bounds.xy) / habitat_ground_bounds.zw;
    if (any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) return vec4(0.0, 0.0, 0.0, 0.5);
    return texture(habitat_ground, uv);
}
float facing_sea(vec3 n, float transmission) {
    return transmission * (0.42 + 0.58 * clamp(-dot(n.xz, swell_heading), 0.0, 1.0));
}
float colony_patch(vec3 p) {
    return 0.5 + 0.5 * sin(p.x * 2.3 + p.z * 1.7 + 1.35 * sin(p.z * 3.1 - p.y * 2.2) + p.y * 3.4);
}
float wrack_cover(vec3 p, vec4 climate) {
    float shore_m = abs((climate.b - 0.5) * 2.0 * SIGNED_SHORE_RANGE_M);
    float high_water = mean_tide_m + reference_offshore_rise_m * climate.a + tidal_amplitude_m + 0.38 * climate.r;
    float strands = colony_patch(p);
    return (1.0 - smoothstep(12.0, 18.0, shore_m)) * smoothstep(0.17, 0.65, strands)
        * (1.0 - smoothstep(0.045, 0.16, abs(p.y - high_water + 0.035 * (strands - 0.5))));
}
#endif
