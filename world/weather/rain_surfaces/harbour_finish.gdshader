shader_type spatial;
#include "rain_surface.gdshaderinc"
#include "res://world/weather/shore_impact/coast_wet_surface.gdshaderinc"

uniform sampler2D base_map : source_color, filter_linear_mipmap, repeat_enable;
uniform vec4 tint : source_color = vec4(1.0);
uniform float dry_roughness;
uniform float metallic;
uniform float absorbency;
varying vec3 local_position;

void vertex() {
    rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
    local_position = VERTEX;
    wet_coast_point = (wet_coast_from_world * MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
    ALBEDO = texture(base_map, UV).rgb * tint.rgb;
    ROUGHNESS = dry_roughness;
    METALLIC = metallic;
    float run = sin(dot(local_position.xz, vec2(17.0, 19.0)) + 0.7 * sin(local_position.y * 2.1));
    rain_finish(surface_moisture(rain_face), 0.5 + 0.48 * run, absorbency, ALBEDO, ROUGHNESS);
    coat_with_seawater(seawater_film(wet_coast_point), ALBEDO, ROUGHNESS);
}
