shader_type spatial;
#include "rain_surface.gdshaderinc"
#include "res://world/weather/shore_impact/coast_wet_surface.gdshaderinc"

#include "res://world/ecology/structure_age.gdshaderinc"
// Values correspond to HarbourPatina.Substrate and HarbourPatina.Host.
uniform int salt_substrate = 0;
instance uniform int salt_host : instance_index(8) = 0;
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

float quay_fasteners(vec3 p) {
    float head = -0.82;
    float under_bolt = max(runoff_from(p.x + 1.07, head - p.y, 0.92, 0.043),
        runoff_from(p.x + 0.06, head - p.y, 0.92, 0.043));
    return under_bolt * (1.0 - smoothstep(0.12, 0.30, abs(p.z - 4.77)));
}

void harbour_patina(vec3 p, float run, inout vec3 color, inout float rough) {
    float height = salt_host == 1 ? p.y : wet_coast_point.y;
    float dose = face_salt(rain_face, height);
    if (salt_substrate == 1 || salt_substrate == 2) {
        float fleck = smoothstep(0.54, 0.90, run) * dose;
        vec3 patina = salt_substrate == 2 ? vec3(0.069, 0.205, 0.156) : vec3(0.20, 0.176, 0.15);
        color = mix(color, patina, 0.68 * fleck);
        rough = mix(rough, 0.81, fleck);
    }
    if (salt_host == 1 || salt_substrate == 3) scale_at_draft(height, run, color, rough);
    if (salt_host == 2) {
        color = mix(color, vec3(0.236, 0.069, 0.029), 0.72 * quay_fasteners(p));
        if (rain_face.y > 0.65 && (salt_substrate == 4 || salt_substrate == 5))
            walked_planks(1.0 - smoothstep(0.38, 1.45, abs(p.x)), run, color, rough);
    }
}

void fragment() {
    ALBEDO = texture(base_map, UV).rgb * tint.rgb;
    ROUGHNESS = dry_roughness;
    METALLIC = metallic;
    float run = sin(dot(local_position.xz, vec2(17.0, 19.0)) + 0.7 * sin(local_position.y * 2.1));
    harbour_patina(local_position, 0.5 + 0.5 * run, ALBEDO, ROUGHNESS);
    rain_finish(surface_moisture(rain_face), 0.5 + 0.48 * run, absorbency, ALBEDO, ROUGHNESS);
    coat_with_seawater(seawater_film(wet_coast_point), ALBEDO, ROUGHNESS);
}
