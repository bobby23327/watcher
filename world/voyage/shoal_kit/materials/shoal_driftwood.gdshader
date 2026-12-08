shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"

uniform sampler2D albedo_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D orm_map : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform float tide_level = 0.0;
uniform float uv_scale = 1.0;
uniform float normal_strength : hint_range(0.0, 2.0) = 1.0;
uniform vec4 salt_frost_tint : source_color = vec4(0.792, 0.804, 0.780, 1.0);

varying float wood_elevation;
varying vec3 wood_local;

void vertex() {
	wood_local = VERTEX;
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	wood_elevation = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	vec2 uv = UV * uv_scale;
	vec3 tex = texture(albedo_map, uv).rgb;
	vec3 orm = texture(orm_map, uv).rgb;

	// COLOR.rgb carries baked vertex AO and subtle per-log bleached silver / warm heartwood variation.
	vec3 vertex_tint = mix(vec3(0.50), vec3(1.08), pow(clamp(COLOR.rgb, vec3(0.0), vec3(1.0)), vec3(0.58)));
	vec3 pigment = tex * vertex_tint;
	float rel_h = wood_elevation - tide_level;
	// Capillary wicking draws seawater slightly higher along deep wood splits (low orm.r).
	float wick = (1.0 - orm.r) * 0.20 + 0.06 * sin(wood_local.x * 2.1 + wood_local.z * 1.7);
	float tide_wet = 1.0 - smoothstep(-0.08, 0.45, rel_h - wick);

	float salt_band = smoothstep(0.26, 0.62, rel_h) * (1.0 - smoothstep(0.88, 1.45, rel_h));
	float face_up = clamp(normalize(rain_face).y, 0.0, 1.0);
	float salt_frost = salt_band * smoothstep(0.32, 0.82, orm.r) * (0.45 + 0.55 * face_up) * 0.34;
	pigment = mix(pigment, salt_frost_tint.rgb * vertex_tint, salt_frost);
	pigment *= mix(1.0, 0.58, tide_wet);

	float roughness = clamp(mix(orm.g, 0.94, salt_frost * 0.65), 0.16, 0.96);
	roughness = mix(roughness, mix(0.18, 0.32, orm.g), tide_wet);

	ALBEDO = pigment;
	ROUGHNESS = roughness;
	METALLIC = 0.0;
	SPECULAR = mix(0.28, 0.52, tide_wet);
	AO = mix(0.64, 1.0, orm.r);
	AO_LIGHT_AFFECT = 0.32;
	NORMAL_MAP = texture(normal_map, uv).rgb;
	NORMAL_MAP_DEPTH = normal_strength;

	float moisture = surface_moisture(rain_face);
	rain_finish(moisture * (1.0 - tide_wet * 0.72), 1.0 - orm.r, 0.40, ALBEDO, ROUGHNESS);

	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	land_sun_visibility = surface_directional_transmission(world, solar_direction);
	land_specular = SPECULAR;
	painted_form_strength = mix(0.32, 0.50, smoothstep(0.20, 0.80, ROUGHNESS));
	vec3 sky_n = normalize(mix(NORMAL, VIEW_MATRIX[1].xyz, 0.18));
	IRRADIANCE = land_sky_fill(sky_n, INV_VIEW_MATRIX, world);
}
