#include "res://world/weather/flow_sampling.gdshaderinc"

uniform sampler2D lens_flow : repeat_disable, filter_linear;
uniform sampler2D previous_flow : repeat_disable, filter_linear;
uniform sampler2D water_detail : repeat_enable, filter_linear_mipmap;
uniform float film_time;
const float FLOW_CYCLE_SECONDS = 2.0;
const vec2 DETAIL_TILES_PER_HEIGHT = vec2(2.3, 1.35);

vec3 flow_at(vec2 uv, float blend) {
    return mix(texture(previous_flow, uv).rgb, texture(lens_flow, uv).rgb, blend);
}

vec3 film_flow(vec2 uv, float blend) {
    // Cubic B-spline weights pair adjacent cells into four bilinear taps. The depth gradient stays smooth at grid lines.
    vec2 size = vec2(textureSize(lens_flow, 0));
    vec2 cell = uv * size - 0.5;
    vec2 t = fract(cell), s = 1.0 - t;
    vec2 w0 = s * s * s / 6.0, w3 = t * t * t / 6.0;
    vec2 left = (4.0 - 6.0 * t * t + 3.0 * t * t * t) / 6.0 + w0;
    vec2 right = 1.0 - left;
    vec2 centre = floor(cell) + 0.5;
    vec2 lo = (centre - w0 / left) / size;
    vec2 hi = (centre + 1.0 + w3 / right) / size;
    vec3 upper = mix(flow_at(lo, blend), flow_at(vec2(hi.x, lo.y), blend), right.x);
    vec3 lower = mix(flow_at(vec2(lo.x, hi.y), blend), flow_at(hi, blend), right.x);
    return mix(upper, lower, right.y);
}

vec2 film_ripples(vec2 position_h, vec3 flow) {
    vec2 velocity = flow.rg / max(flow.b, 0.000001);
    vec2 travel = velocity * DETAIL_TILES_PER_HEIGHT * FLOW_CYCLE_SECONDS;
    vec2 slope = sample_flowing_detail(water_detail, position_h * DETAIL_TILES_PER_HEIGHT,
        travel, film_time / FLOW_CYCLE_SECONDS).rg - 0.5;
    return slope * smoothstep(0.0, 0.04, length(velocity)) * smoothstep(0.0, 0.25, flow.b);
}
