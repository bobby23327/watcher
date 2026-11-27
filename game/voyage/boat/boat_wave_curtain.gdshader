shader_type spatial;
render_mode blend_mix, depth_draw_always, cull_disabled, shadows_disabled, diffuse_burley, specular_schlick_ggx;

#include "res://world/weather/sea_scattering.gdshaderinc"

uniform sampler2D whitewater_atlas : source_color, filter_linear, repeat_disable;
uniform float flow_time;
uniform float daylight = 1.0;
uniform float squall = 0.0;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);

const float CURTAIN_VOLUME_DEPTH_M = 3.7;
const float CURTAIN_SEAL_DEPTH_M = 7.5;
const float MINIMUM_WATER_THICKNESS_M = 0.09;
const float MAXIMUM_WATER_THICKNESS_M = 2.6;
const float MINIMUM_EXIT_COSINE = 0.24;
const vec3 DARK_SEAL = vec3(0.008, 0.027, 0.037);

float hash_cell(vec2 p) {
	vec3 q = fract(p.xyx * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float flow_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(p));
	return mix(mix(hash_cell(cell), hash_cell(cell + vec2(1.0, 0.0)), t.x),
			mix(hash_cell(cell + vec2(0.0, 1.0)), hash_cell(cell + 1.0), t.x), t.y);
}

vec2 crest_foam(vec2 uv, vec2 flow, float ripple) {
	float crest = uv.y + (ripple - 0.5) * 0.17;
	float plunge = flow_noise(flow * vec2(2.7, 0.8));
	float cap = (1.0 - smoothstep(0.024, 0.33 + plunge * 0.27, crest));
	vec2 tile = vec2(fract((uv.x + flow_time * 0.18) * 0.56),
			clamp(0.22 + crest * 0.76 + plunge * 0.12, 0.12, 0.88));
	vec2 alternate = vec2(fract(tile.x + 0.5), tile.y);
	const vec2 AERATION = vec2(1.0, 0.0);
	float main = texture(whitewater_atlas, (AERATION + mix(vec2(0.05), vec2(0.95), tile)) * 0.5).a;
	float seam = texture(whitewater_atlas, (AERATION + mix(vec2(0.05), vec2(0.95), alternate)) * 0.5).a;
	float curl = mix(seam, main, smoothstep(0.0, 0.21, min(tile.x, 1.0 - tile.x)));
	float lace = smoothstep(0.48, 0.8, plunge + ripple * 0.17);
	return vec2(cap * (0.37 + 0.53 * curl + 0.10 * lace), lace * (1.0 - smoothstep(0.2, 1.75, crest)));
}

vec3 curtain_radiance(float depth, float ripple, float froth, vec3 normal, vec3 to_eye, vec3 to_sun) {
	float volume = smoothstep(0.0, CURTAIN_VOLUME_DEPTH_M, depth);
	float thickness = mix(MINIMUM_WATER_THICKNESS_M, MAXIMUM_WATER_THICKNESS_M, volume);
	float exit_cosine = max(abs(dot(normal, to_eye)), MINIMUM_EXIT_COSINE);
	float path_m = thickness * mix(0.86, 1.14, ripple) / exit_cosine;
	SeaMedium sea = sea_water_medium(squall, froth * 0.42);
	vec3 transmission = exp(-(sea.absorption + sea.scattering) * path_m);
	float into_sun = sea_forward_scatter(dot(-to_sun, to_eye));
	float thin = (1.0 - volume) * (1.0 - froth);
	vec3 sky = sea_sky_fill * (0.28 + 0.30 * thin);
	vec3 sun = sea_scatter_irradiance.rgb * (0.65 * thin * into_sun * daylight);
	return mix(DARK_SEAL, sky * (0.12 + 0.19 * thin), transmission) + sun * transmission * SEA_STORM_CREST_SCATTER;
}

vec3 curtain_flow(vec2 uv) {
	vec2 flow = vec2(uv.x, uv.y - flow_time * 1.85);
	float fold = flow_noise(flow * vec2(2.7, 0.64));
	float filaments = flow_noise(vec2(flow.x * 15.5 + fold * 1.8, flow.y * 1.1));
	float lace = flow_noise(vec2(flow.x * 35.0 + filaments * 1.7, flow.y * 4.1));
	float ripple = mix(mix(fold, filaments, 0.61), lace, 0.23);
	vec2 foam = crest_foam(uv, flow, ripple);
	float streak = smoothstep(0.56, 0.83, filaments * 0.72 + lace * 0.28);
	float runoff = streak * (1.0 - smoothstep(0.14, 2.45, uv.y)) * (0.24 + foam.y * 0.46);
	float froth = clamp(foam.x + foam.y * 0.34 + runoff, 0.0, 1.0);
	return vec3(ripple, streak, froth);
}

void fragment() {
	// The curtain and its underwater skirt must occlude the scene across the full opening.
	ALPHA = 1.0;
	vec3 flow = UV.y < CURTAIN_SEAL_DEPTH_M ? curtain_flow(UV) : vec3(0.5, 0.0, 0.0);
	float froth = flow.z;
	vec3 clear_water = vec3(0.024, 0.105, 0.125) * (0.74 + 0.48 * flow.x)
			+ vec3(0.014, 0.038, 0.043) * flow.y;
	float depth = smoothstep(0.0, CURTAIN_VOLUME_DEPTH_M, UV.y);
	vec3 water = mix(clear_water, DARK_SEAL, depth);
	vec3 foam = vec3(0.72, 0.79, 0.79) * (0.72 + 0.33 * flow.x);
	ALBEDO = mix(water, foam, froth) * mix(0.64, 1.0, daylight);
	ROUGHNESS = mix(0.22, 0.75, froth);
	SPECULAR = mix(0.31, 0.13, froth);
	vec3 to_sun = normalize(mat3(VIEW_MATRIX) * sea_scatter_to_sun);
	vec3 volume = curtain_radiance(UV.y, flow.x, froth, NORMAL, VIEW, to_sun);
	EMISSION = mix(volume, foam * sea_sky_fill * 0.48, froth);
}
