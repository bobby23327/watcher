shader_type canvas_item;
render_mode unshaded;
#include "res://game/storm_optics/glass_state.gdshaderinc"

uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear_mipmap;
const int IMPACT_ROW = 4;
const float RECOVERY_SECONDS = 0.56;
varying flat float strength;

void vertex() {
    vec4 impact = texelFetch(glass_particles, ivec2(INSTANCE_ID, IMPACT_ROW), 0);
    strength = impact.z * smoothstep(0.0, RECOVERY_SECONDS, impact.w - glass_time);
    if (strength > 0.0) {
        float radius = mix(0.042, 0.086, impact.z) * lens_size.y;
        VERTEX = impact.xy * lens_size + VERTEX * (2.0 * radius);
    } else {
        VERTEX = vec2(-1.0);
    }
}

void fragment() {
    vec2 p = 2.0 * UV - 1.0;
    float falloff = max(0.0, 1.0 - dot(p, p));
    float blur = strength * falloff * falloff * falloff;
    if (blur <= 0.001) discard;
    // Reduce both the blur diameter and its contribution toward the edge to avoid a visible disc.
    float diameter = 1.0 + blur * 0.028 / SCREEN_PIXEL_SIZE.y;
    float lod = max(0.0, log2(diameter) - 1.0);
    vec2 step_uv = SCREEN_PIXEL_SIZE * diameter * 0.27;
    vec2 a = vec2(0.87, 0.50) * step_uv;
    vec2 b = vec2(-0.50, 0.87) * step_uv;
    vec3 light = textureLod(scene, SCREEN_UV + a, lod).rgb + textureLod(scene, SCREEN_UV - a, lod).rgb;
    light += textureLod(scene, SCREEN_UV + b, lod).rgb + textureLod(scene, SCREEN_UV - b, lod).rgb;
    COLOR = vec4(0.25 * light, blur);
}
