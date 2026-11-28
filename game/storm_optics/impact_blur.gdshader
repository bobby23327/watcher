shader_type canvas_item;
render_mode unshaded;
#include "res://game/storm_optics/glass_state.gdshaderinc"

uniform sampler2D wet_scene : hint_screen_texture, repeat_disable, filter_linear;
const int IMPACT_ROW = 4;
const float BLUR_SIGMA_HEIGHTS = 0.005;
const float CONTACT_RISE_SECONDS = 0.035;
const float GAUSSIAN_WEIGHTS[5] = { 0.0625, 0.25, 0.375, 0.25, 0.0625 };
varying flat float strength;

void vertex() {
    vec4 impact = texelFetch(glass_particles, ivec2(INSTANCE_ID, IMPACT_ROW), 0);
    float remaining = impact.w - glass_time;
    if (remaining > 0.0) {
        vec2 profile = texelFetch(glass_particles, ivec2(INSTANCE_ID, 2), 0).zw;
        float age = profile.y - remaining;
        strength = impact.z * smoothstep(0.0, CONTACT_RISE_SECONDS, age) * smoothstep(0.0, profile.y, remaining);
        VERTEX = impact.xy * lens_size + VERTEX * (2.0 * profile.x * lens_size.y);
    } else {
        VERTEX = vec2(-1.0);
    }
}

vec3 blurred_wet_scene(vec2 uv, vec2 pixel) {
    // Level zero includes the freshly drawn water and reflected highlights.
    vec2 stride = pixel * (BLUR_SIGMA_HEIGHTS / pixel.y);
    vec3 light = vec3(0.0);
    for (int y = 0; y < 5; y++) {
        for (int x = 0; x < 5; x++) {
            vec2 tap = vec2(float(x - 2), float(y - 2));
            vec2 offset = mat2(vec2(0.94, 0.34), vec2(-0.34, 0.94)) * tap * stride;
            light += GAUSSIAN_WEIGHTS[x] * GAUSSIAN_WEIGHTS[y] * textureLod(wet_scene, uv + offset, 0.0).rgb;
        }
    }
    return light;
}

void fragment() {
    vec2 p = 2.0 * UV - 1.0;
    float falloff = max(0.0, 1.0 - dot(p, p));
    float blur = strength * falloff * falloff * falloff;
    if (blur <= 0.001) discard;
    // All contacts mix toward the same filtered wet image, so overlapping footprints add coverage in either order.
    COLOR = vec4(blurred_wet_scene(SCREEN_UV, SCREEN_PIXEL_SIZE), blur);
}
