#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"

uniform sampler2D coastal_return_sources : hint_default_black, repeat_disable, filter_nearest;
uniform sampler2D coastal_return_history : hint_default_black, repeat_disable, filter_nearest;

const float RETURN_SOURCE_BIAS = 128.0;
const float RETURN_MAX_RADIUS_M = 3.45;
const float RETURN_SPREAD_PER_SECOND = 1.25;
const vec2 RETURN_EDGE_WIDTH_M = vec2(0.65, 1.15);

vec3 coastal_return_ring(vec2 offset, float age, float energy, float footprint) {
    float distance_m = length(offset);
    float front = RETURN_MAX_RADIUS_M * (1.0 - exp(-RETURN_SPREAD_PER_SECOND * age));
    float band = (distance_m - front) / mix(RETURN_EDGE_WIDTH_M.x, RETURN_EDGE_WIDTH_M.y, age / SURGE_LANDING_RIPPLES_S);
    float pulse = smoothstep(0.0, 0.18, age) * (1.0 - smoothstep(0.62, SURGE_LANDING_RIPPLES_S, age));
    float weight = energy * pulse * (1.0 - smoothstep(0.55, 1.0, abs(band)));
    float resolved = 1.0 - smoothstep(0.18, 0.78, footprint);
    vec2 slope = -offset / max(distance_m, 0.18) * (0.18 * resolved * weight * sin(band * 3.14159265));
    return vec3(slope, weight * (1.0 - smoothstep(0.06, 0.75, abs(band + 0.18))));
}

vec3 coastal_returns_at(vec2 p, float clock, float footprint, ivec2 source) {
    vec3 response = vec3(0.0);
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
        vec4 landing = texelFetch(coastal_return_history, spray_landing_pixel(source, slot), 0);
        float age = clock - landing.w;
        if (landing.w <= 0.0 || age <= 0.0 || age >= SURGE_LANDING_RIPPLES_S) continue;
        vec4 contact = texelFetch(coastal_return_history, spray_record_pixel(source, slot, 0), 0);
        float energy = contact.z * max(surge_coverage(contact), water_body_energy(contact));
        response += coastal_return_ring(p - landing.xz, age, energy, footprint);
    }
    return response;
}

vec3 coastal_returns(vec2 p, float clock, float footprint) {
    ivec2 pixel = ivec2(floor(p + 0.5 * float(SPRAY_FIELD_SIDE)));
    if (any(lessThan(pixel, ivec2(0))) || any(greaterThanEqual(pixel, ivec2(SPRAY_FIELD_SIDE)))) return vec3(0.0);
    if (textureSize(coastal_return_history, 0).y < SPRAY_FIELD_SIDE * SPRAY_HISTORY_SLOTS * (SPRAY_HISTORY_BANDS + 2)) return vec3(0.0);
    vec4 pairs = texelFetch(coastal_return_sources, pixel, 0);
    vec3 response = vec3(0.0);
    if (pairs.r > 0.0) response += coastal_returns_at(p, clock, footprint, pixel + ivec2(round(pairs.rg * 255.0) - RETURN_SOURCE_BIAS));
    if (pairs.b > 0.0) response += coastal_returns_at(p, clock, footprint, pixel + ivec2(round(pairs.ba * 255.0) - RETURN_SOURCE_BIAS));
    return vec3(clamp(response.xy, vec2(-0.25), vec2(0.25)), min(response.z, 1.0));
}
