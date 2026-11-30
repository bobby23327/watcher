shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/weather/rain_surfaces/porch_wetness.gdshaderinc"

uniform vec4 base_pigment : source_color = vec4(1.0);
uniform float base_roughness : hint_range(0, 1) = 0.84;
uniform float base_specular : hint_range(0, 1) = 0.5;
varying vec3 paving_pigment;
varying float paving_upward;

void vertex() {
    vec3 srgb = COLOR.rgb;
    paving_pigment = mix(pow((srgb + 0.055) / 1.055, vec3(2.4)), srgb / 12.92,
        lessThanEqual(srgb, vec3(0.04045)));
    paving_upward = normalize(MODEL_NORMAL_MATRIX * NORMAL).y;
    porch_wetness_uv = project_porch_wetness(VERTEX);
}

void fragment() {
    const float STONE_ABSORBENCY = 0.38;
    const float FILM_ROUGHNESS = 0.11;
    vec2 water = porch_ground_water(vec2(0.0));
    ALBEDO = base_pigment.rgb * paving_pigment;
    ROUGHNESS = base_roughness;
    SPECULAR = base_specular;
    if (water.x > 0.0 || water.y > 0.0) {
        float pigment_luma = dot(paving_pigment, vec3(0.2126, 0.7152, 0.0722));
        // The authored darker stones and joints can retain a thin film before their neighbors.
        float recess = 1.0 - smoothstep(0.20, 0.85, pigment_luma);
        float pool = rain_surface_pool(water.y, recess, paving_upward);
        float damp = water.x * max(0.0, paving_upward);
        rain_finish(damp, recess, STONE_ABSORBENCY, ALBEDO, ROUGHNESS);
        ROUGHNESS = mix(ROUGHNESS, FILM_ROUGHNESS, pool);
    }
}
