shader_type spatial;
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://game/voyage/boat/launch_brush.gdshaderinc"

#include "res://game/voyage/boat/boat_wet_surface.gdshaderinc"

uniform sampler2D enamel_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;

void fragment() {
	vec2 plate = vec2(launch_point.z + launch_point.x * 0.23, launch_point.y);
	float mottling = texture(enamel_map, plate * vec2(0.43, 0.81)).r;
	float tooth = texture(enamel_map, plate * vec2(1.7, 4.8) + 0.31).g;
	float faded = smoothstep(0.12, 0.54, launch_point.y) * (0.46 + mottling * 0.7);
	vec3 enamel = mix(vec3(0.245, 0.048, 0.029), vec3(0.39, 0.108, 0.062), faded);
	float scuff_height = 0.29 + 0.043 * sin(plate.x * 3.3) + 0.013 * sin(plate.x * 12.0);
	float dragged = (1.0 - smoothstep(0.002, 0.014, abs(plate.y - scuff_height))) * smoothstep(0.24, 0.42, mottling);
	float salt = (1.0 - smoothstep(0.035, 0.17, plate.y)) * (0.6 + tooth);
	float wet = max(launch_wet_contact(launch_point), launch_wet_weather.x * 0.58);
	salt *= (1.0 - 0.87 * wet) * (1.0 - 0.35 * launch_wet_weather.x);
	ALBEDO = mix(enamel * (0.81 + 0.65 * mottling), vec3(0.23, 0.19, 0.143), dragged * 0.8);
	ALBEDO = mix(ALBEDO, vec3(0.185, 0.165, 0.128), salt * 0.30);
	ROUGHNESS = 0.48 + faded * 0.17 + dragged * 0.13 - salt * 0.16;
	PaintSample stroke = launch_strokes(1.76);
	ALBEDO = laid_pigment(ALBEDO, stroke, 0.91) * mix(1.0, 0.64, wet);
	NORMAL = bristle_normal(NORMAL, VIEW_MATRIX * MODEL_MATRIX, stroke, mix(0.78, 0.19, wet));
	ROUGHNESS = mix(ROUGHNESS, 0.13 + 0.06 * mottling, wet);
	vec2 drip = launch_wet_drip(launch_point, wet);
	NORMAL = normalize(NORMAL + 0.075 * (TANGENT * drip.x + BINORMAL * drip.y));
	METALLIC = 0.10;
	SPECULAR = 0.50;
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	painted_form_strength = mix(0.88, 0.52, wet);
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
}
