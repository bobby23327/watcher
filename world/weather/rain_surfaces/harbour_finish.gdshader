shader_type spatial;
#include "rain_surface.gdshaderinc"

uniform sampler2D base_map : source_color, filter_linear_mipmap, repeat_enable;
uniform vec4 tint : source_color = vec4(1.0);
uniform float dry_roughness;
uniform float metallic;
uniform float absorbency;
varying vec3 local_position;

void vertex() {
    rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    local_position = VERTEX;
}

void fragment() {
    ALBEDO = texture(base_map, UV).rgb * tint.rgb;
    ROUGHNESS = dry_roughness;
    METALLIC = metallic;
    float run = sin(dot(local_position.xz, vec2(17.0, 19.0)) + 0.7 * sin(local_position.y * 2.1));
    rain_finish(surface_moisture(rain_face), 0.5 + 0.48 * run, absorbency, ALBEDO, ROUGHNESS);
}
