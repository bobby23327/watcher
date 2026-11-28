shader_type canvas_item;
render_mode unshaded;
#include "res://game/storm_optics/wet_water.gdshaderinc"
#include "res://game/storm_optics/glass_state.gdshaderinc"

varying flat vec4 drop;
varying flat vec2 along;
varying flat vec2 cap_scale;

void vertex() {
    vec4 state = texelFetch(glass_particles, ivec2(INSTANCE_ID, 1), 0);
    bool sliding = state.w == 2.0;
    if (pinned_drop(state) || sliding) {
        vec4 bead = texelFetch(glass_particles, ivec2(INSTANCE_ID, 0), 0);
        vec4 pose = displayed_bead(INSTANCE_ID, bead, state.x);
        along = state.yz;
        float drag = 0.0;
        if (sliding) {
            vec2 motion = texelFetch(glass_particles, ivec2(INSTANCE_ID, 2), 0).xy;
            along = normalize(vec2(motion.y, 1.0));
            drag = smoothstep(0.015, 0.32, motion.x * length(vec2(motion.y, 1.0)));
        }
        vec2 axis_x = vec2(along.y, -along.x);
        float size = smoothstep(0.0018, 0.009, pose.z);
        float sag = size * smoothstep(0.035, 0.18, pose.w) * 0.34 + 0.66 * drag;
        // Surface tension pulls the footprint back after the initial impact and opposes stretching during travel.
        float impact = size * exp(-22.0 * pose.w) * cos(36.0 * pose.w);
        cap_scale = vec2(1.0 + 0.36 * impact - 0.10 * drag, 1.0 + 0.24 * impact + 0.20 * size + 0.52 * drag);
        drop = vec4(sag, bead.w, pose.w, pose.z);
        VERTEX = pose.xy * lens_size + mat2(axis_x, along) * (VERTEX * cap_scale) * (CAP_QUAD_WIDTH * pose.z * lens_size.y);
    } else {
        VERTEX = vec2(-1.0);
    }
}

// Pull the upper contact line into a neck while retaining a rounded, heavier downhill lobe.
vec2 cap_profile(vec2 p, float size, float phase, float sag, out vec2 slope) {
    float taper = 0.12 * size + 0.28 * sag;
    float width = 1.0 + taper * clamp(p.y, -1.0, 1.0);
    float bend = 0.13 * size * sin(phase);
    vec2 q = vec2((p.x - bend * p.y * p.y) / width, p.y);
    float angle = atan(q.y, q.x + 0.00001);
    float edge = 1.0 + size * (0.046 * sin(3.0 * angle + phase) + 0.018 * sin(5.0 * angle - phase));
    // Transform the dome gradient along with its footprint so a stretched head bends the scene across its narrow axis.
    float dx = q.x / width;
    slope = vec2(dx, q.y - dx * (2.0 * bend * p.y + q.x * taper)) / (edge * cap_scale);
    return q / edge;
}

void fragment() {
    vec2 p = (vec2(UV.x, 1.0 - UV.y) - 0.5) * CAP_QUAD_WIDTH;
    float phase = drop.y * 6.283185;
    float size = smoothstep(0.0018, 0.009, drop.w);
    vec2 slope;
    vec2 q = cap_profile(p, size, phase, drop.x, slope);
    float r = length(q);
    float d = r - 1.0;
    // A finite aperture spreads a fine bead over a larger footprint than its sharply projected cap.
    float defocus = clamp(0.34 + 0.0014 / drop.w, 0.42, 1.25);
    float aa = sqrt(pow(fwidth(d) * 0.56, 2.0) + defocus * defocus);
    float cover = 1.0 - smoothstep(-aa, aa, d);
    if (cover <= 0.002) discard;
    vec2 right = vec2(along.y, -along.x);
    vec2 n = (right * slope.x + along * slope.y) / max(1.0, length(slope));
    float spread = 0.030 + min(0.14, drop.w * 13.0);
    float hit = (1.0 - smoothstep(0.035, 0.19, drop.z)) * (1.0 - smoothstep(0.58, 1.0, r));
    vec3 col = water_light(SCREEN_UV, n, spread, SCREEN_PIXEL_SIZE, defocus, hit, cover);
    float opacity = mix(0.91, 0.42, smoothstep(0.30, 1.25, defocus));
    COLOR = vec4(col, cover * opacity * smoothstep(-0.025, 0.025, drop.z));
}
