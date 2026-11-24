shader_type canvas_item;
render_mode unshaded;

#include "res://game/storm_optics/wet_water.gdshaderinc"
#include "res://game/storm_optics/lens_flow.gdshaderinc"

float hash(vec2 i) {
    vec3 p = fract(i.xyx * vec3(0.1031, 0.0973, 0.1099));
    p += dot(p, p.yzx + 33.33);
    return fract((p.x + p.y) * p.z);
}

float grain(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 t = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), t.x),
        mix(hash(i + vec2(0.0, 1.0)), hash(i + 1.0), t.x), t.y);
}

void fragment() {
    vec3 flow = texture(lens_flow, UV).rgb;
    vec2 margin = (UV - 0.5) * vec2(2.14, 1.80);
    float periphery = smoothstep(0.30, 1.0, length(margin));
    if (flow.b <= 0.16 || periphery == 0.0) discard;
    vec2 metric = vec2(SCREEN_PIXEL_SIZE.x / SCREEN_PIXEL_SIZE.y, 1.0);
    vec2 p = UV / metric;
    // The contact line stays pinned to the deposited water while ripples travel through it.
    float field = flow.b * (0.36 + 0.64 * periphery) + 0.30 * grain(p * vec2(25.0, 12.0)) - 0.50;
    vec2 slope = vec2(dFdx(field), dFdy(field)) / (26.0 * SCREEN_PIXEL_SIZE.y);
    float sheet = smoothstep(-0.055, 0.11, field) * smoothstep(0.16, 0.43, flow.b) * periphery;
    if (sheet < 0.002) discard;
    // The meniscus refracts more strongly than the flatter interior of a connected sheet.
    float rim = exp(-50.0 * abs(field - 0.028));
    vec2 normal = clamp(slope + 0.85 * film_ripples(p, flow), vec2(-1.0), vec2(1.0));
    vec3 image = water_light(SCREEN_UV, normal, 0.017 + 0.032 * rim, SCREEN_PIXEL_SIZE, 0.22, 0.0);
    COLOR = vec4(image, sheet * (0.51 + 0.22 * rim));
}
