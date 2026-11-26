shader_type canvas_item;
render_mode unshaded;
#include "res://game/storm_optics/wet_water.gdshaderinc"
#include "res://game/storm_optics/glass_state.gdshaderinc"

varying flat vec4 drop;
varying flat vec2 along;

void vertex() {
    vec4 state = texelFetch(glass_particles, ivec2(INSTANCE_ID, 1), 0);
    bool sliding = state.w == 2.0;
    if (pinned_drop(state) || sliding) {
        vec4 bead = texelFetch(glass_particles, ivec2(INSTANCE_ID, 0), 0);
        along = state.yz;
        if (sliding) {
            float drift = texelFetch(glass_particles, ivec2(INSTANCE_ID, 2), 0).y;
            along = normalize(vec2(drift, 1.0));
        }
        vec2 axis_x = vec2(along.y, -along.x);
        float sag = sliding ? 1.0 : step(RELEASE_RADIUS, bead.z) * smoothstep(0.04, 0.18, state.x);
        drop = vec4(sag, bead.w, state.x, bead.z);
        VERTEX = bead.xy * lens_size + mat2(axis_x, along) * VERTEX * (CAP_QUAD_WIDTH * bead.z * lens_size.y);
    } else {
        VERTEX = vec2(-1.0);
    }
}

vec2 cap_profile(vec2 p, float size, float phase, float sag) {
    float y = p.y / (1.01 + size * (0.29 + 0.13 * cos(phase)) + 0.36 * sag);
    float taper = (0.24 * size + 0.17 * sag) * clamp(y, -1.0, 1.0);
    float pinch = (0.97 + 0.09 * size * sin(phase)) * (1.0 + taper);
    float bend = 0.17 * size * sin(phase) * y * y;
    return vec2((p.x - bend) / pinch, y);
}

void fragment() {
    vec2 p = (vec2(UV.x, 1.0 - UV.y) - 0.5) * CAP_QUAD_WIDTH;
    float phase = drop.y * 6.283185;
    float size = smoothstep(0.0018, 0.009, drop.w);
    vec2 q = cap_profile(p, size, phase, drop.x);
    float r = length(q);
    float angle = atan(q.y, q.x + 0.00001);
    float edge = 1.0 + size * (0.074 * sin(3.0 * angle + phase) + 0.023 * sin(5.0 * angle - phase));
    float d = r - edge;
    // A finite aperture spreads a fine bead over a larger footprint than its sharply projected cap.
    float defocus = clamp(0.31 + 0.00165 / drop.w, 0.35, 1.25);
    float aa = sqrt(pow(fwidth(d) * 0.56, 2.0) + defocus * defocus);
    float cover = 1.0 - smoothstep(-aa, aa, d);
    if (cover <= 0.002) discard;
    vec2 right = vec2(along.y, -along.x);
    vec2 slope = q / max(r, 0.0001) * min(1.0, pow(r / edge, 0.79));
    vec2 n = (right * slope.x + along * slope.y) * (1.0 - 0.14 * min(defocus, 1.0));
    float spread = 0.016 + min(0.092, drop.w * 8.3);
    float hit = (1.0 - smoothstep(0.035, 0.19, drop.z)) * (1.0 - smoothstep(0.58, 1.0, r));
    vec3 col = water_light(SCREEN_UV, n, spread, SCREEN_PIXEL_SIZE, defocus, hit);
    float opacity = mix(0.72, 0.29, smoothstep(0.35, 1.25, defocus));
    COLOR = vec4(col, cover * opacity * smoothstep(-0.025, 0.025, drop.z));
}
