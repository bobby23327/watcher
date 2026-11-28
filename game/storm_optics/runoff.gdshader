shader_type canvas_item;
render_mode unshaded;
#include "res://game/storm_optics/wet_water.gdshaderinc"
#include "res://game/storm_optics/lens_flow.gdshaderinc"
#include "res://game/storm_optics/glass_state.gdshaderinc"

varying flat vec2 widths;
varying flat vec2 bank_slopes;
varying flat float quad_half_width;
varying flat float inlet_fraction;

vec2 joined_slopes(int slot, vec4 path, float seed, out bool joined) {
    float aspect = lens_size.x / lens_size.y;
    float slope = aspect * (path.z - path.x) / max(path.w - path.y, 0.000001);
    int upstream = int(texelFetch(glass_trails, ivec2(slot, 2), 0).x) - 1;
    joined = false;
    if (upstream >= 0) {
        vec4 prior = texelFetch(glass_trails, ivec2(upstream, 0), 0);
        vec4 shape = texelFetch(glass_trails, ivec2(upstream, 1), 0);
        joined = shape.w == seed && prior.zw == path.xy && retained_width(shape.z) > 0.0;
        if (joined) return vec2(aspect * (prior.z - prior.x) / max(prior.w - prior.y, 0.000001), slope);
    }
    return vec2(slope);
}

void vertex() {
    vec4 state = texelFetch(glass_trails, ivec2(INSTANCE_ID, 1), 0);
    widths = state.xy * retained_width(state.z);
    float widest = max(widths.x, widths.y);
    if (widest > 0.0) {
        vec4 segment = displayed_segment(INSTANCE_ID, state.w);
        vec2 a = segment.xy * lens_size;
        vec2 b = segment.zw * lens_size;
        quad_half_width = widest * 1.65 + 0.0024 + 1.5 / lens_size.y;
        bool joined;
        bank_slopes = joined_slopes(INSTANCE_ID, segment, state.w, joined);
        inlet_fraction = joined ? 0.0 : 1.5 * widths.x / max(segment.w - segment.y, 0.000001);
        // Horizontal end rows meet the next deposited segment at a turn.
        VERTEX = mix(a, b, VERTEX.y + 0.5) + vec2(2.0 * quad_half_width * lens_size.y * VERTEX.x, 0.0);
    } else {
        VERTEX = vec2(-1.0);
    }
}

void fragment() {
    float x = (UV.x * 2.0 - 1.0) * quad_half_width;
    float along = 1.0 - UV.y;
    float width = mix(widths.x, widths.y, along);
    float aperture = 0.0019 / max(width, 0.0001);
    float aa = max(fwidth(x) * 0.6, width * clamp(0.43 + aperture, 0.5, 1.8));
    float cover = 1.0 - smoothstep(-aa, aa, abs(x) - width);
    cover *= smoothstep(0.0, aa * 1.4, width);
    if (inlet_fraction > 0.0) cover *= smoothstep(0.0, inlet_fraction, along);
    if (cover <= 0.002) discard;
    float side = clamp(x / max(width, 0.00001), -1.0, 1.0);
    float bank_slope = side * (1.35 - 0.35 * side * side);
    float slope = mix(bank_slopes.x, bank_slopes.y, smoothstep(0.0, 1.0, along));
    vec2 n = normalize(vec2(1.0, -slope)) * bank_slope;
    vec2 position_h = SCREEN_UV * vec2(SCREEN_PIXEL_SIZE.y / SCREEN_PIXEL_SIZE.x, 1.0);
    vec3 flow = film_flow(SCREEN_UV, step_blend);
    n += film_ripples(position_h, flow) * (0.42 * (1.0 - abs(side)));
    float spread = 0.012 + min(0.055, width * 6.0);
    vec3 col = water_light(SCREEN_UV, n, spread, SCREEN_PIXEL_SIZE, clamp(aperture, 0.45, 1.15), 0.0, cover);
    // The curved meniscus concentrates transmitted light along one bank of the film.
    float bank = dot(n, normalize(vec2(-0.93, -0.37)));
    float rim = smoothstep(0.50, 0.95, abs(side));
    col *= 1.0 + rim * (0.24 * max(bank, 0.0) - 0.23 * max(-bank, 0.0));
    COLOR = vec4(col, cover * (0.48 + 0.16 * rim));
}
