shader_type spatial;
render_mode cull_disabled;
#include "res://world/weather/environment_time.gdshaderinc"

global uniform sampler2D impasto_tile : repeat_enable, filter_linear_mipmap_anisotropic;
uniform float rain : hint_range(0,1);
uniform float current : hint_range(0,1) = 0.3;
instance uniform float rough_finish = 0.66;
instance uniform float metal_finish = 0.0;
uniform float pile_water_y = 0.0;
uniform vec2 pile_flow = vec2(0.0);
instance uniform bool kelp = false;
varying vec2 stroke_uv;

void vertex() {
    vec3 world = (MODEL_MATRIX * vec4(VERTEX,1.0)).xyz;
    stroke_uv = (world.xz + world.y*vec2(0.41,0.79))*1.7;
    if (kelp) {
        float immersed = 1.0 - smoothstep(-0.06, 0.08, world.y - pile_water_y);
        float sway = COLOR.a * COLOR.a * current * immersed;
        VERTEX.y *= mix(0.24, 1.0, immersed);
        VERTEX += inverse(mat3(MODEL_MATRIX)) * vec3(pile_flow.x, 0.0, pile_flow.y) * (0.045 * sway);
        VERTEX.x += sway*(0.065*sin(ENVIRONMENT_TIME*1.3+world.z)+0.018*sin(ENVIRONMENT_TIME*2.1+world.x));
    }
}
void fragment() {
    vec4 stroke = texture(impasto_tile,stroke_uv);
    vec3 pigment = clamp(COLOR.rgb,vec3(0.0),vec3(1.0));
    ALBEDO = pigment*pigment * mix(vec3(0.89,0.95,1.05),vec3(1.10,1.02,0.90),stroke.a) * (1.0-0.19*rain);
    ROUGHNESS = clamp(rough_finish+(stroke.b-0.5)*0.12-rain*0.18,0.18,1.0);
    METALLIC = clamp(metal_finish,0.0,0.78);
    SPECULAR = 0.36;
}
