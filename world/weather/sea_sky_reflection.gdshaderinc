#include "res://world/weather/sea_sky_roughness.gdshaderinc"

uniform sampler2D sea_sky_previous : repeat_disable, filter_linear;
uniform sampler2D sea_sky_current : repeat_disable, filter_linear;
uniform sampler2D sea_sky_previous_ggx : repeat_disable, filter_linear;
uniform sampler2D sea_sky_current_ggx : repeat_disable, filter_linear;
uniform float sea_sky_blend = 1.0;
uniform bool sea_sky_bound = false;
uniform bool sea_sky_previous_filtered = false;
uniform bool sea_sky_current_filtered = false;

vec3 filtered_sea_sky(sampler2D atlas, vec2 uv, float roughness) {
	if (roughness <= 0.0) return texture(atlas, uv).rgb;
	// Average neighbouring sky directions within the water's specular lobe.
	float spread = 0.16 * roughness * roughness;
	vec2 a = vec2(0.92, 0.38) * spread;
	vec2 b = vec2(-a.y, a.x);
	return 0.25 * (texture(atlas, uv + a).rgb + texture(atlas, uv - a).rgb
			+ texture(atlas, uv + b).rgb + texture(atlas, uv - b).rgb);
}

vec3 rough_sea_sky(sampler2D atlas, sampler2D prefiltered, vec2 uv, float roughness, bool ready) {
	if (!ready) return filtered_sea_sky(atlas, uv, roughness);
	float position = clamp(roughness, 0.0, 1.0) * float(SEA_SKY_ROUGHNESS_LEVELS);
	int level = int(ceil(position)) - 1;
	if (level < 0) return textureLod(atlas, uv, 0.0).rgb;
	vec3 upper = textureLod(prefiltered, sea_sky_level_uv(uv, level), 0.0).rgb;
	float blend = position - float(level);
	if (blend >= 0.9999) return upper;
	vec3 lower = level == 0
			? textureLod(atlas, uv, 0.0).rgb
			: textureLod(prefiltered, sea_sky_level_uv(uv, level - 1), 0.0).rgb;
	return mix(lower, upper, blend);
}

vec3 sea_reflection_air(vec3 point_km, vec3 ray, vec2 weather) {
	return wall_twilight_radiance(maritime_atmosphere(ray, weather.x, weather.y), point_km, ray);
}

vec3 sea_sky_radiance(vec3 point_km, vec3 ray, float roughness, vec2 weather, float horizon_gain) {
	const float HORIZON_BLEND_HEIGHT = 0.045;
	if (!sea_sky_bound || ray.y <= 0.0) return sea_reflection_air(point_km, ray, weather) * horizon_gain;
	vec2 uv = sea_sky_coordinates(ray);
	vec3 sky = rough_sea_sky(sea_sky_current, sea_sky_current_ggx, uv, roughness, sea_sky_current_filtered);
	if (sea_sky_blend < 1.0)
		sky = mix(rough_sea_sky(sea_sky_previous, sea_sky_previous_ggx, uv, roughness, sea_sky_previous_filtered),
				sky, sea_sky_blend);
	if (ray.y >= HORIZON_BLEND_HEIGHT) return sky;
	return mix(sea_reflection_air(point_km, ray, weather) * horizon_gain, sky, smoothstep(0.0, HORIZON_BLEND_HEIGHT, ray.y));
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
