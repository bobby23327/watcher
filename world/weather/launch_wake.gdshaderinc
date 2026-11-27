uniform sampler2D launch_wake_field : hint_default_black, repeat_enable, filter_linear;
uniform vec4 launch_wake_bounds;
uniform vec2 launch_wake_torus_offset;
uniform vec4 launch_bow;
uniform vec2 launch_bow_direction;

const float WAKE_DENSITY_CUTOFF = 0.012;
const float WAKE_BOW_RANGE_M = 20.0;
const float WAKE_GRAVITY_MPS2 = 9.81;

vec4 sample_launch_wake(vec2 world_xz, float view_range) {
    if (launch_wake_bounds.w <= 0.0 || view_range >= 98.0) return vec4(0.0);
    vec2 window = (world_xz - launch_wake_bounds.xy) * launch_wake_bounds.z;
    if (any(lessThanEqual(window, vec2(0.0))) || any(greaterThanEqual(window, vec2(1.0)))) return vec4(0.0);
    vec2 uv = window + launch_wake_torus_offset;
    vec4 wash = textureLod(launch_wake_field, uv, 0.0);
    if (max(wash.r, wash.g) <= WAKE_DENSITY_CUTOFF) return vec4(0.0);
    float range_fade = 1.0 - smoothstep(65.0, 98.0, view_range);
    return wash * (launch_wake_bounds.w * range_fade);
}

vec2 launch_bow_slope(vec2 world_xz, float footprint) {
    if (launch_bow.w <= 0.0) return vec2(0.0);
    vec2 point = world_xz - launch_bow.xy;
    if (dot(point, point) >= WAKE_BOW_RANGE_M * WAKE_BOW_RANGE_M) return vec2(0.0);
    vec2 direction = launch_bow_direction;
    vec2 across = vec2(-direction.y, direction.x);
    float down = -dot(point, direction);
    float side = dot(point, across);
    vec2 arc = vec2(side, 0.74 * down);
    float radius = length(arc);
    float wing = abs(side) - (0.72 + 0.31 * max(0.0, down));
    float spread = 1.06 + 0.08 * radius;
    float cone = 1.0 / (1.0 + 3.2 * wing * wing / (spread * spread));
    float envelope = smoothstep(0.32, 1.15, radius) * (1.0 - smoothstep(2.0, WAKE_BOW_RANGE_M, radius));
    envelope *= mix(1.0, cone, smoothstep(0.0, 3.5, down)) * smoothstep(-5.0, -0.4, down);
    // Two wavelengths keep the wake shoulder from reading as evenly spaced rings.
    float length_m = clamp(TAU * launch_bow.z * launch_bow.z / WAKE_GRAVITY_MPS2 * 0.18, 0.50, 4.5);
    float phase = TAU * radius / length_m;
    float long_band = cos(phase) * (1.0 - smoothstep(0.18, 0.52, footprint / length_m));
    float short_band = cos(phase * 1.71 + 0.6) * (1.0 - smoothstep(0.10, 0.30, footprint / length_m));
    vec2 outward = (across * arc.x - direction * (0.74 * arc.y)) / max(radius, 0.32);
    return outward * ((long_band + 0.38 * short_band) * 0.125 * envelope * launch_bow.w);
}

vec3 launch_wake_normal(vec3 normal, vec2 slope) {
    return normalize(normal - vec3(slope.x, 0.0, slope.y) * normal.y);
}
