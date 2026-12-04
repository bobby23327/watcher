shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"

uniform float tide_level = 0.0;

varying flat vec4 debris_custom;
varying flat float debris_seed;
varying vec3 debris_local;
varying float debris_elevation;

float debris_hash(vec2 cell) {
	vec3 p = fract(cell.xyx * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

void vertex() {
	debris_local = VERTEX;
	debris_custom = INSTANCE_CUSTOM;
	vec3 origin = MODEL_MATRIX[3].xyz;
	debris_seed = debris_hash(origin.xz * 3.17 + vec2(origin.y * 1.91));
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	debris_elevation = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	// INSTANCE_CUSTOM contract (safe when unset/zero):
	// r = warm/cool tint variation (0.5 neutral), g = dry roughness override (0 -> default 0.78),
	// b = organic gloss/wetness boost (e.g. kelp wrack), a = grain scale bias.
	float has_custom = step(0.001, dot(abs(debris_custom), vec4(1.0)));
	float tint_var = has_custom > 0.5 ? (debris_custom.r - 0.5) * 2.0 : (debris_seed - 0.5) * 1.4;
	float base_rough = debris_custom.g > 0.001 ? clamp(debris_custom.g, 0.16, 0.96) : mix(0.70, 0.86, debris_seed);
	float organic_gloss = clamp(debris_custom.b, 0.0, 1.0);
	float grain_freq = mix(18.0, 38.0, has_custom > 0.5 ? debris_custom.a : debris_seed);

	vec2 gp = (debris_local.xz + vec2(debris_local.y * 0.73)) * grain_freq;
	float grain_fade = 1.0 - smoothstep(0.25, 1.15, max(fwidth(gp.x), fwidth(gp.y)));
	float grain = (debris_hash(floor(gp)) - 0.5) * grain_fade;

	vec3 tint_shift = mix(vec3(0.92, 0.96, 1.03), vec3(1.08, 1.02, 0.93), clamp(tint_var * 0.5 + 0.5, 0.0, 1.0));
	vec3 pigment = COLOR.rgb * tint_shift * (0.90 + 0.16 * (tint_var * 0.5 + 0.5) + grain * 0.18);

	float rel_h = debris_elevation - tide_level;
	float tide_wet = 1.0 - smoothstep(-0.06, 0.38, rel_h);
	float total_wet = clamp(max(tide_wet, organic_gloss * 0.65), 0.0, 1.0);
	pigment *= mix(1.0, 0.56, tide_wet);

	float roughness = mix(base_rough, 0.24, organic_gloss * 0.65);
	roughness = mix(roughness, 0.15, tide_wet);

	ALBEDO = pigment;
	ROUGHNESS = clamp(roughness, 0.12, 0.96);
	METALLIC = 0.0;
	SPECULAR = mix(0.30, 0.54, total_wet);

	float moisture = surface_moisture(rain_face);
	rain_finish(moisture * (1.0 - tide_wet * 0.72), 0.5 + grain, 0.42, ALBEDO, ROUGHNESS);

	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	land_sun_visibility = surface_directional_transmission(world, solar_direction);
	land_specular = SPECULAR;
	painted_form_strength = 0.62;
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world);
}
