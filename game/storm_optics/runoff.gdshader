shader_type canvas_item;
render_mode unshaded;
#include "res://game/storm_optics/wet_water.gdshaderinc"
#include "res://game/storm_optics/lens_flow.gdshaderinc"
#include "res://game/storm_optics/glass_state.gdshaderinc"

varying flat vec4 strip;

void vertex() {
    vec4 state = texelFetch(glass_trails, ivec2(INSTANCE_ID, 1), 0);
    vec2 widths = state.xy * retained_width(state.z);
    float widest = max(widths.x, widths.y);
    if (widest > 0.0) {
        vec4 segment = texelFetch(glass_trails, ivec2(INSTANCE_ID, 0), 0);
        vec2 a = segment.xy * lens_size;
        vec2 b = segment.zw * lens_size;
        float half_width = (widest * 1.5 + 0.0024) * lens_size.y + 1.5;
        // Horizontal end rows meet the next deposited segment at a turn.
        VERTEX = mix(a, b, VERTEX.y + 0.5) + vec2(2.0 * half_width * VERTEX.x, 0.0);
        strip = vec4(widths * lens_size.y / half_width, (b.x - a.x) / max(b.y - a.y, 0.0001), widest);
    } else {
        VERTEX = vec2(-1.0);
    }
}

void fragment() {
    float x = UV.x * 2.0 - 1.0;
    float width = mix(strip.x, strip.y, 1.0 - UV.y);
    float aperture = 0.0019 / max(strip.w, 0.0001);
    float aa = max(fwidth(x) * 0.6, width * clamp(0.29 + aperture, 0.35, 1.8));
    float cover = 1.0 - smoothstep(-aa, aa, abs(x) - width);
    cover *= smoothstep(0.0, aa * 1.4, width);
    if (cover <= 0.002) discard;
    float side = clamp(x / max(width, 0.001), -1.0, 1.0);
    float bank_slope = side * (1.35 - 0.35 * side * side);
    vec2 n = normalize(vec2(1.0, -strip.z)) * bank_slope;
    vec2 position_h = SCREEN_UV * vec2(SCREEN_PIXEL_SIZE.y / SCREEN_PIXEL_SIZE.x, 1.0);
    vec3 flow = texture(lens_flow, SCREEN_UV).rgb;
    n += film_ripples(position_h, flow) * (0.42 * (1.0 - abs(side)));
    float spread = 0.012 + min(0.055, strip.w * 6.0);
    vec3 col = water_light(SCREEN_UV, n, spread, SCREEN_PIXEL_SIZE, clamp(aperture, 0.35, 1.15), 0.0);
    // The curved meniscus concentrates transmitted light along one bank of the film.
    float bank = dot(n, normalize(vec2(-0.93, -0.37)));
    float rim = smoothstep(0.50, 0.95, abs(side));
    col *= 1.0 + rim * (0.24 * max(bank, 0.0) - 0.23 * max(-bank, 0.0));
    COLOR = vec4(col, cover * (0.48 + 0.16 * rim));
}
