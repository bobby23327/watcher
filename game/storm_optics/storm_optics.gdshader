shader_type canvas_item;
render_mode unshaded;
#include "res://game/storm_optics/wet_water.gdshaderinc"
#include "res://game/storm_optics/glass_state.gdshaderinc"

varying flat vec4 drop;
varying flat vec2 along;

void vertex() {
    vec4 state = texelFetch(glass_particles, ivec2(INSTANCE_ID, 1), 0);
    if (pinned_drop(state)) {
        vec4 bead = texelFetch(glass_particles, ivec2(INSTANCE_ID, 0), 0);
        along = state.yz;
        vec2 axis_x = vec2(along.y, -along.x);
        float release = step(RELEASE_RADIUS, bead.z) * smoothstep(0.04, 0.18, state.x);
        drop = vec4(release, bead.w, state.x, bead.z);
        VERTEX = bead.xy * lens_size + mat2(axis_x, along) * VERTEX * (CAP_QUAD_WIDTH * bead.z * lens_size.y);
    } else {
        VERTEX = vec2(-1.0);
    }
}

void fragment() {
    vec2 p = (vec2(UV.x, 1.0 - UV.y) - 0.5) * CAP_QUAD_WIDTH;
    float phase = drop.y * 6.283185;
    float long_axis = 0.99 + 0.70 * drop.y + 0.24 * drop.x;
    float y = p.y / long_axis;
    float pinch = (0.89 + 0.12 * cos(phase)) * (1.0 + (0.13 + 0.32 * drop.y) * clamp(y, -1.0, 1.0));
    float x = (p.x - 0.22 * sin(phase) * y * y) / pinch;
    vec2 q = vec2(x, y);
    float r = length(q);
    float angle = atan(q.y, q.x + 0.00001);
    float edge = 1.0 + 0.065 * sin(3.0 * angle + phase) + 0.026 * sin(5.0 * angle - phase);
    float d = r - edge;
    // A finite aperture spreads a fine bead over a larger footprint than its sharply projected cap.
    float defocus = clamp(0.31 + 0.00165 / drop.w, 0.35, 1.25);
    float aa = sqrt(pow(fwidth(d) * 0.56, 2.0) + defocus * defocus);
    float cover = 1.0 - smoothstep(-aa, aa, d);
    if (cover <= 0.002) discard;
    vec2 right = vec2(along.y, -along.x);
    vec2 slope = q / max(r, 0.0001) * min(1.0, pow(r / edge, 0.79));
    vec2 n = (right * slope.x + along * slope.y) * (1.0 - 0.14 * min(defocus, 1.0));
    float spread = 0.018 + min(0.087, drop.w * 7.2);
    float hit = (1.0 - smoothstep(0.035, 0.19, drop.z)) * (1.0 - smoothstep(0.58, 1.0, r));
    vec3 col = water_light(SCREEN_UV, n, spread, SCREEN_PIXEL_SIZE, defocus, hit);
    float opacity = mix(0.52, 0.17, smoothstep(0.35, 1.25, defocus));
    COLOR = vec4(col, cover * opacity * (1.0 - drop.x) * smoothstep(-0.025, 0.025, drop.z));
}
