shader_type spatial;
#define LAND_CLEARCOAT
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://game/voyage/boat/launch_brush.gdshaderinc"

#include "res://game/voyage/boat/boat_wet_surface.gdshaderinc"

uniform sampler2D paint : source_color, filter_linear_mipmap_anisotropic, repeat_enable;

void fragment() {
	vec3 pigment = texture(paint, UV).rgb;
	float wear = 1.0 - smoothstep(0.16, 0.40, pigment.g);
	float rain = launch_wet_weather.x;
	ALBEDO = mix(vec3(0.64, 0.60, 0.48), pigment, 0.20 + 0.35 * wear);
	PaintSample stroke = launch_strokes(1.08);
	ALBEDO = laid_pigment(ALBEDO, stroke, 0.88);
	NORMAL = bristle_normal(NORMAL, VIEW_MATRIX * MODEL_MATRIX, stroke, mix(0.88, 0.23, rain));
	ROUGHNESS = mix(0.49 + 0.20 * wear, 0.25, rain);
	METALLIC = 0.04;
	CLEARCOAT = 0.16 + 0.38 * rain;
	CLEARCOAT_ROUGHNESS = 0.24;
	SPECULAR = 0.50;
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	painted_form_strength = 0.86;
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
	land_coat = vec2(CLEARCOAT, CLEARCOAT_ROUGHNESS);
}
