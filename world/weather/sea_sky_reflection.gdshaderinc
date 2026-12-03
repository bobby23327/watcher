#include "res://world/weather/sea_sky_roughness.gdshaderinc"

uniform sampler2D sea_sky_previous : repeat_disable, filter_linear;
uniform sampler2D sea_sky_current : repeat_disable, filter_linear;
uniform sampler2D sea_sky_previous_ggx : repeat_disable, filter_linear;
uniform sampler2D sea_sky_current_ggx : repeat_disable, filter_linear;
uniform float sea_sky_blend = 1.0;
uniform bool sea_sky_bound = false;
uniform bool sea_sky_previous_filtered = false;
uniform bool sea_sky_current_filtered = false;

const float SEA_SKY_HORIZON_BLEND_HEIGHT = 0.045;

struct SeaSkyLobe {
	vec2 upper;
	vec2 lower;
	float upper_weight;
	bool lower_raw;
};

vec3 filtered_sea_sky(sampler2D atlas, vec2 uv, float roughness) {
	if (roughness <= 0.0) return textureLod(atlas, uv, 0.0).rgb;
	// Average neighbouring sky directions within the water's specular lobe.
	float spread = 0.16 * roughness * roughness;
	vec2 a = vec2(0.92, 0.38) * spread;
	vec2 b = vec2(-a.y, a.x);
	return 0.25 * (textureLod(atlas, uv + a, 0.0).rgb + textureLod(atlas, uv - a, 0.0).rgb
			+ textureLod(atlas, uv + b, 0.0).rgb + textureLod(atlas, uv - b, 0.0).rgb);
}

SeaSkyLobe sea_sky_lobe(vec2 uv, float roughness) {
	float position = min(roughness, 1.0) * float(SEA_SKY_ROUGHNESS_LEVELS);
	int level = max(0, int(ceil(position)) - 1);
	float weight = position - float(level);
	vec2 upper = sea_sky_level_uv(uv, level);
	vec2 lower = level > 0 && weight < 1.0 ? sea_sky_level_uv(uv, level - 1) : uv;
	return SeaSkyLobe(upper, lower, weight, level == 0);
}

vec3 sample_sea_sky_lobe(sampler2D raw, sampler2D ggx, SeaSkyLobe lobe) {
	vec3 upper = textureLod(ggx, lobe.upper, 0.0).rgb;
	if (lobe.upper_weight >= 1.0) return upper;
	vec3 lower = lobe.lower_raw ? textureLod(raw, lobe.lower, 0.0).rgb : textureLod(ggx, lobe.lower, 0.0).rgb;
	return mix(lower, upper, lobe.upper_weight);
}

vec3 sample_raw_sea_sky(vec2 uv, float roughness) {
	if (sea_sky_blend >= 1.0) return filtered_sea_sky(sea_sky_current, uv, roughness);
	if (sea_sky_blend <= 0.0) return filtered_sea_sky(sea_sky_previous, uv, roughness);
	return mix(filtered_sea_sky(sea_sky_previous, uv, roughness), filtered_sea_sky(sea_sky_current, uv, roughness), sea_sky_blend);
}

vec3 sample_sea_sky_cache(vec2 uv, float roughness) {
	// A cut uses the same raw atlas at both endpoints while the new GGX map fades in.
	if (roughness <= 0.0 && sea_sky_current_filtered && !sea_sky_previous_filtered)
		return textureLod(sea_sky_current, uv, 0.0).rgb;
	if (roughness <= 0.0 || !sea_sky_current_filtered) return sample_raw_sea_sky(uv, roughness);
	SeaSkyLobe lobe = sea_sky_lobe(uv, roughness);
	if (sea_sky_blend >= 1.0) return sample_sea_sky_lobe(sea_sky_current, sea_sky_current_ggx, lobe);
	vec3 previous = sea_sky_previous_filtered ? sample_sea_sky_lobe(sea_sky_previous, sea_sky_previous_ggx, lobe)
			: filtered_sea_sky(sea_sky_previous, uv, roughness);
	if (sea_sky_blend <= 0.0) return previous;
	return mix(previous, sample_sea_sky_lobe(sea_sky_current, sea_sky_current_ggx, lobe), sea_sky_blend);
}

vec3 sea_reflection_air(vec3 point_km, vec3 ray, vec2 weather) {
	return wall_twilight_radiance(maritime_atmosphere(ray, weather.x, weather.y), point_km, ray);
}

vec3 sea_sky_radiance(vec3 point_km, vec3 ray, float roughness, vec2 weather, float horizon_gain) {
	if (!sea_sky_bound || ray.y <= 0.0) return sea_reflection_air(point_km, ray, weather) * horizon_gain;
	vec3 sky = sample_sea_sky_cache(sea_sky_coordinates(ray), roughness);
	if (ray.y >= SEA_SKY_HORIZON_BLEND_HEIGHT) return sky;
	float height_blend = smoothstep(0.0, SEA_SKY_HORIZON_BLEND_HEIGHT, ray.y);
	return mix(sea_reflection_air(point_km, ray, weather) * horizon_gain, sky, height_blend);
}

vec3 local_reflected_sky(vec3 point_km, vec3 ray, vec3 atlas_ray, float roughness, vec2 weather, float horizon, float open_sector) {
	vec3 captured = sea_sky_radiance(point_km, atlas_ray, roughness, weather, horizon);
	if (open_sector <= 0.0) { return captured; }
	float sky_path = mix(horizon, 1.0, smoothstep(0.02, 0.12, ray.y));
	return mix(captured, sea_reflection_air(point_km, ray, weather) * sky_path, open_sector);
}

vec3 sea_sky_radiance(vec3 ray, float roughness, float storm, float calm) {
	return sea_sky_radiance(vec3(0.0), ray, roughness, vec2(storm, calm), 1.0);
}
