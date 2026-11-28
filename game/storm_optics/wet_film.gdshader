shader_type canvas_item;
render_mode unshaded;

#include "res://game/storm_optics/wet_water.gdshaderinc"
#include "res://game/storm_optics/lens_flow.gdshaderinc"

uniform float step_blend = 1.0;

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
    vec3 flow = film_flow(UV, step_blend);
    vec2 margin = (UV - 0.5) * vec2(2.14, 1.80);
    float periphery = smoothstep(0.30, 1.0, length(margin));
    vec2 metric = vec2(SCREEN_PIXEL_SIZE.x / SCREEN_PIXEL_SIZE.y, 1.0);
    vec2 p = UV / metric;
    // The contact line stays pinned to the deposited water while ripples travel through it.
    float field = flow.b * (0.36 + 0.64 * periphery) + 0.30 * grain(p * vec2(25.0, 12.0)) - 0.50;
    vec2 slope = vec2(dFdx(field), dFdy(field)) / (26.0 * SCREEN_PIXEL_SIZE.y);
    float sheet = smoothstep(-0.12, 0.16, field) * smoothstep(0.16, 0.43, flow.b) * periphery;
    if (sheet < 0.002) discard;
    // A shallow film scatters nearby scenery. Its bank only shifts the centre of the blur by a few pixels.
    float rim = exp(-22.0 * abs(field - 0.028));
    vec2 normal = slope + 1.35 * film_ripples(p, flow);
    normal *= inversesqrt(1.0 + dot(normal, normal));
    vec2 sample_uv = SCREEN_UV - normal * metric * sheet * (0.006 + 0.012 * rim);
    float diameter = 1.0 + sheet * mix(0.003, 0.010, flow.b) / SCREEN_PIXEL_SIZE.y;
    vec3 transmitted = textureLod(scene, sample_uv, 0.0).rgb;
    vec3 light = mix(transmitted, refracted_bundle(sample_uv, SCREEN_PIXEL_SIZE, diameter), 0.50 + 0.16 * sheet);
    COLOR = vec4(light, sheet * (0.58 + 0.16 * rim));
}
