shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"

uniform sampler2D albedo_map : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D normal_map : hint_normal, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D orm_map : hint_default_white, filter_linear_mipmap_anisotropic, repeat_enable;

uniform float tide_level = 0.0;
uniform float uv_scale = 1.0;
uniform float normal_strength : hint_range(0.0, 2.0) = 1.0;
uniform vec4 tidal_algae_tint : source_color = vec4(0.184, 0.243, 0.169, 1.0);

varying float prop_elevation;
varying vec3 prop_local;

float prop_hash(vec2 cell) {
	vec3 p = fract(cell.xyx * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float prop_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(p));
	float lo = mix(prop_hash(cell), prop_hash(cell + vec2(1.0, 0.0)), t.x);
	float hi = mix(prop_hash(cell + vec2(0.0, 1.0)), prop_hash(cell + vec2(1.0, 1.0)), t.x);
	return mix(lo, hi, t.y);
}

void vertex() {
	prop_local = VERTEX;
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	prop_elevation = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	// Atlas UV contract: V in [0.0, 0.5) = tarred vertical piling/boat timber; V in [0.5, 1.0] = horizontal braided rope.
	vec2 uv = UV * uv_scale;
	vec3 tex = texture(albedo_map, uv).rgb;
	vec3 orm = texture(orm_map, uv).rgb;

	vec3 pigment = tex * COLOR.rgb;
	float rel_h = prop_elevation - tide_level;
	float fouling_n = prop_noise(prop_local.xz * 2.1 + vec2(prop_local.y * 0.55));
	float wick = (1.0 - orm.r) * 0.16;
	float tide_wet = 1.0 - smoothstep(-0.10, 0.45, rel_h - wick + (fouling_n - 0.5) * 0.14);

	float algae_band = (1.0 - smoothstep(0.06, 0.55, rel_h + (fouling_n - 0.5) * 0.24)) * smoothstep(-1.60, -0.35, rel_h);
	float algae = algae_band * (0.42 + 0.58 * smoothstep(0.25, 0.75, fouling_n));

	pigment = mix(pigment, tidal_algae_tint.rgb * (0.72 + 0.45 * orm.r), algae * 0.72);
	pigment *= mix(1.0, 0.52, tide_wet);

	float roughness = mix(orm.g, 0.28, algae * 0.68);
	roughness = mix(roughness, mix(0.20, 0.36, orm.g), tide_wet);

	ALBEDO = pigment;
	ROUGHNESS = clamp(roughness, 0.18, 0.96);
	METALLIC = 0.0;
	SPECULAR = mix(0.28, 0.50, tide_wet);
	AO = orm.r;
	AO_LIGHT_AFFECT = 0.74;
	NORMAL_MAP = texture(normal_map, uv).rgb;
	NORMAL_MAP_DEPTH = normal_strength;

	float moisture = surface_moisture(rain_face);
	rain_finish(moisture * (1.0 - tide_wet * 0.72), 1.0 - orm.r, 0.56, ALBEDO, ROUGHNESS);

	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	land_sun_visibility = surface_directional_transmission(world, solar_direction);
	land_specular = SPECULAR;
	painted_form_strength = mix(0.45, 0.68, smoothstep(0.20, 0.80, ROUGHNESS));
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world);
}
