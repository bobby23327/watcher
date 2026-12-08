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
uniform vec4 algae_collar_tint : source_color = vec4(0.141, 0.180, 0.125, 1.0);
uniform vec4 barnacle_crust_tint : source_color = vec4(0.620, 0.616, 0.565, 1.0);

const vec3 BUOY_LUMA = vec3(0.2126, 0.7152, 0.0722);

varying float buoy_elevation;
varying vec3 buoy_local;

float buoy_hash(vec2 cell) {
	vec3 p = fract(cell.xyx * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float buoy_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(p));
	float lo = mix(buoy_hash(cell), buoy_hash(cell + vec2(1.0, 0.0)), t.x);
	float hi = mix(buoy_hash(cell + vec2(0.0, 1.0)), buoy_hash(cell + vec2(1.0, 1.0)), t.x);
	return mix(lo, hi, t.y);
}

void vertex() {
	buoy_local = VERTEX;
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	buoy_elevation = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	vec2 uv = UV * uv_scale;
	vec3 tex = texture(albedo_map, uv).rgb;
	vec3 orm = texture(orm_map, uv).rgb;

	// Vertex color contract: COLOR.rgb = original maritime paint/rubber/rust pigment, COLOR.a = paint-survival mask.
	float tex_luma = dot(tex, BUOY_LUMA);
	float warm_chroma = max(tex.r - tex.b, 0.0) + max(tex.r - tex.g, 0.0) * 0.5;
	float rel_warm = warm_chroma / (tex_luma + 0.035);
	float tex_rust = smoothstep(0.18, 0.52, rel_warm) * (1.0 - smoothstep(0.24, 0.48, tex_luma));
	float tex_salt = smoothstep(0.45, 0.68, tex_luma) * (1.0 - smoothstep(0.08, 0.22, rel_warm));

	float paint_mask = clamp(COLOR.a, 0.0, 1.0);
	float color_luma = dot(COLOR.rgb, BUOY_LUMA);
	float color_warm = max(COLOR.r - COLOR.b, 0.0);
	float is_rubber = (1.0 - paint_mask) * (1.0 - smoothstep(0.020, 0.042, color_luma)) * (1.0 - smoothstep(0.008, 0.025, color_warm));
	float plate_value = clamp(tex_luma / 0.32, 0.42, 1.44);

	vec3 base_col = max(COLOR.rgb, vec3(0.075));
	vec3 painted_hull = base_col * plate_value;
	painted_hull = mix(painted_hull, tex * 1.04, tex_salt * 0.72);
	vec3 bare_surface = base_col * mix(0.76, 1.26, clamp(tex_luma / 0.34, 0.0, 1.15));
	bare_surface = mix(bare_surface, tex * 0.88, tex_rust * (1.0 - is_rubber) * 0.76);

	float paint_survives = paint_mask * (1.0 - tex_rust * 0.92);
	vec3 undercoat = mix(bare_surface, tex * 0.92, paint_mask);
	vec3 pigment = mix(undercoat, painted_hull, paint_survives);

	float roughness = mix(orm.g, mix(0.62, 0.78, orm.g), is_rubber);
	float metallic = orm.b * mix(1.0, 0.45, paint_survives) * (1.0 - is_rubber * 0.96);

	// Live waterline tidal wetting plus dark algae and chalky barnacle fouling collar.
	float rel_h = buoy_elevation - tide_level;
	vec2 collar_p = buoy_local.xz + vec2(buoy_local.y * 0.65, -buoy_local.y * 0.42);
	float collar_n = buoy_noise(collar_p * 2.4);
	float tide_wet = 1.0 - smoothstep(-0.10, 0.44, rel_h + (collar_n - 0.5) * 0.20);
	float algae_band = (1.0 - smoothstep(0.04, 0.56, rel_h + (collar_n - 0.5) * 0.24)) * smoothstep(-1.50, -0.25, rel_h);
	float algae = algae_band * (0.45 + 0.55 * smoothstep(0.28, 0.74, collar_n));

	float speck_fw = max(fwidth(collar_p.x), fwidth(collar_p.y));
	float speck_res = 1.0 - smoothstep(0.015, 0.075, speck_fw);
	float barnacle_band = smoothstep(-0.14, 0.14, rel_h) * (1.0 - smoothstep(0.30, 0.74, rel_h + (collar_n - 0.5) * 0.18));
	float barnacle_grain = buoy_noise(collar_p * 26.0);
	float barnacles = barnacle_band * smoothstep(0.56, 0.82, collar_n * 0.55 + barnacle_grain * 0.45) * (0.35 + 0.65 * speck_res);

	pigment = mix(pigment, algae_collar_tint.rgb * (0.76 + 0.42 * orm.r), algae * 0.78);
	pigment = mix(pigment, barnacle_crust_tint.rgb * (0.82 + 0.28 * barnacle_grain), barnacles * 0.74);
	roughness = mix(roughness, 0.28, algae * 0.72);
	roughness = mix(roughness, 0.90, barnacles * 0.80);
	metallic *= (1.0 - algae * 0.88) * (1.0 - barnacles * 0.92);

	pigment *= mix(1.0, 0.62, tide_wet);
	roughness = mix(roughness, min(roughness, 0.16), tide_wet);

	ALBEDO = pigment;
	ROUGHNESS = clamp(roughness, 0.12, 0.96);
	// Salt-oxidized wreck metal keeps enough dielectric diffuse response for hemisphere sky fill in shadows.
	METALLIC = clamp(metallic, 0.0, 0.28);
	SPECULAR = mix(0.42, 0.58, tide_wet);
	AO = mix(0.62, 1.0, orm.r);
	AO_LIGHT_AFFECT = 0.32;
	NORMAL_MAP = texture(normal_map, uv).rgb;
	NORMAL_MAP_DEPTH = normal_strength;

	float moisture = surface_moisture(rain_face);
	rain_finish(moisture * (1.0 - tide_wet * 0.75), 1.0 - orm.r, mix(0.28, 0.42, tex_rust), ALBEDO, ROUGHNESS);

	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	land_sun_visibility = surface_directional_transmission(world, solar_direction);
	land_specular = SPECULAR;
	painted_form_strength = mix(0.28, 0.48, smoothstep(0.18, 0.78, ROUGHNESS)) * (1.0 - METALLIC * 0.40);
	vec3 sky_n = normalize(mix(NORMAL, VIEW_MATRIX[1].xyz, 0.20));
	IRRADIANCE = land_sky_fill(sky_n, INV_VIEW_MATRIX, world);
}
