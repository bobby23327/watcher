shader_type spatial;
#define LAND_CLEARCOAT
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://game/voyage/boat/launch_brush.gdshaderinc"

uniform sampler2D pigment_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec4 pigment_tint : source_color = vec4(1.0);
uniform float roughness : hint_range(0.0, 1.0) = 0.52;
uniform float metallic : hint_range(0.0, 1.0) = 0.0;
uniform float varnish : hint_range(0.0, 1.0) = 0.0;
uniform float brush_tile_m = 0.68;

void fragment() {
	PaintSample stroke = launch_strokes(brush_tile_m);
	vec3 pigment = texture(pigment_map, UV).rgb * pigment_tint.rgb;
	ALBEDO = laid_pigment(pigment, stroke, mix(0.92, 0.43, metallic));
	NORMAL = bristle_normal(NORMAL, VIEW_MATRIX * MODEL_MATRIX, stroke, mix(0.72, 0.25, metallic));
	ROUGHNESS = clamp(roughness + 0.085 * (0.5 - stroke.ridge), 0.10, 0.98);
	METALLIC = metallic;
	CLEARCOAT = varnish;
	CLEARCOAT_ROUGHNESS = 0.27;
	SPECULAR = 0.50;
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	painted_form_strength = mix(0.90, 0.45, metallic);
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
	land_coat = vec2(CLEARCOAT, CLEARCOAT_ROUGHNESS);
}
