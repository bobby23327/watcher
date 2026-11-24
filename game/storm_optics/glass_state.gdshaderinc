uniform sampler2D glass_particles : repeat_disable, filter_nearest;
uniform sampler2D glass_trails : repeat_disable, filter_nearest;
uniform vec2 lens_size;
uniform float glass_time;

const float RELEASE_RADIUS = 0.0074;
const float CAP_QUAD_WIDTH = 7.8;
const int SCATTER_TRAIL_STRIDE = 32;

bool pinned_drop(vec4 state) {
    return state.w == 1.0;
}

float retained_width(float birth_time) {
    return 1.0 - smoothstep(0.55, 3.8, glass_time - birth_time);
}
