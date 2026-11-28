uniform sampler2D glass_particles : repeat_disable, filter_nearest;
uniform sampler2D glass_trails : repeat_disable, filter_nearest;
uniform vec2 lens_size;
uniform float glass_time;
uniform float step_blend = 1.0;

const float RELEASE_RADIUS = 0.0074;
const float CAP_QUAD_WIDTH = 7.8;
const int SCATTER_TRAIL_STRIDE = 32;

bool pinned_drop(vec4 state) {
    return state.w == 1.0;
}

vec4 displayed_bead(int slot, vec4 bead, float age) {
    vec4 previous = texelFetch(glass_particles, ivec2(slot, 3), 0);
    return mix(previous, vec4(bead.xyz, age), step_blend);
}

vec4 displayed_segment(int slot, float seed) {
    vec4 path = texelFetch(glass_trails, ivec2(slot, 0), 0);
    // A live head owns the downstream end of its tip. Completed segments stay on the glass.
    if (slot < textureSize(glass_particles, 0).x) {
        vec4 bead = texelFetch(glass_particles, ivec2(slot, 0), 0);
        if (bead.z > 0.0 && bead.w == seed)
            path.zw = mix(texelFetch(glass_particles, ivec2(slot, 3), 0).xy, path.zw, step_blend);
    }
    return path;
}

float retained_width(float birth_time) {
    return 1.0 - smoothstep(0.55, 3.8, glass_time - birth_time);
}
