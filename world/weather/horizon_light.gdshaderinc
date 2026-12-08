uniform vec3 solar_direction = vec3(0.0, 0.358, 0.934);

#include "res://world/weather/atmosphere/appearance.gdshaderinc"
#include "res://world/weather/cloud_wall_lighting.gdshaderinc"

const vec3 TWILIGHT_DIFFUSE_HORIZON = vec3(0.153, 0.191, 0.241);
const vec3 SQUALL_RAIN_SHADOW_HORIZON = vec3(0.21, 0.245, 0.275);
const vec3 SQUALL_LOW_SUN_OPENING = vec3(1.02, 0.86, 0.66);
const vec3 SQUALL_HIGH_SUN_OPENING = vec3(0.54, 0.59, 0.63);
const vec3 OVERCAST_ZENITH_BASE = vec3(0.068, 0.084, 0.102);
const vec3 OVERCAST_DAY_ZENITH = vec3(0.064, 0.078, 0.095);
const float FAIR_HORIZON_FALLOFF = 6.4;
const float OVERCAST_HORIZON_FALLOFF = 8.8;

float sky_daylight() {
	return smoothstep(-0.18, 0.24, solar_direction.y);
}

float twilight() {
	return smoothstep(-0.24, -0.04, solar_direction.y) * (1.0 - smoothstep(0.02, 0.27, solar_direction.y));
}

// East is +X on the island clock. The transition runs while the sun crosses the meridian.
float sunset_weight() {
	return smoothstep(-0.65, 0.65, -solar_direction.x);
}

float sunward_horizon(vec3 ray) {
	float facing = max(dot(ray.xz, solar_direction.xz) / max(length(solar_direction.xz), 0.001), 0.0);
	return facing * facing;
}

float squall_daylight(float squall) {
	return squall * smoothstep(0.0, 0.12, solar_direction.y);
}

vec3 squall_horizon(vec3 ray) {
	// A low sun lights a narrow opening under the deck. A high sun reaches the rain as luminous diffuse silver mist.
	float high_sun = smoothstep(0.12, 0.85, solar_direction.y);
	vec3 opening = mix(SQUALL_LOW_SUN_OPENING, SQUALL_HIGH_SUN_OPENING, high_sun);
	float facing = sunward_horizon(ray);
	return mix(SQUALL_RAIN_SHADOW_HORIZON, opening, mix(facing * facing, 0.16 + 0.55 * facing, high_sun));
}

vec3 twilight_horizon(float facing) {
	vec3 solar_rim = mix_solar_palette(vec3(0.96, 0.45, 0.31), vec3(1.20, 0.48, 0.19), sunset_weight());
	float rim_light = smoothstep(-0.16, 0.015, solar_direction.y);
	solar_rim = mix(vec3(0.47, 0.103, 0.14), solar_rim, rim_light);
	return mix_solar_palette(TWILIGHT_DIFFUSE_HORIZON, solar_rim, facing * facing);
}

vec3 wall_twilight_radiance(vec3 radiance, vec3 point_km, vec3 ray) {
	if (cloud_wall_front.w <= 0.0) { return radiance; }
	float solar_glow = twilight() * sunward_horizon(ray);
	if (solar_glow <= 0.0) { return radiance; }
	float shadow = 1.0 - wall_projected_beam_transmission(point_km, solar_direction);
	// Retain the cool diffuse horizon when the direct source of the warm glow is screened.
	return mix(radiance, min(radiance, TWILIGHT_DIFFUSE_HORIZON), shadow * solar_glow);
}

vec3 painted_horizon(vec3 ray, float squall, float anomaly) {
	float fair = (1.0 - squall) * (1.0 - anomaly);
	float facing = sunward_horizon(ray);
	float high_sun = smoothstep(0.12, 0.85, solar_direction.y);
	vec3 lit_air = mix(vec3(0.91, 0.78, 0.61), vec3(0.68, 0.76, 0.79), high_sun);
	vec3 horizon = mix(vec3(0.024, 0.040, 0.063), mix(vec3(0.37, 0.48, 0.56), lit_air, facing * fair), sky_daylight());
	vec3 rim = mix(vec3(0.156, 0.204, 0.25), twilight_horizon(facing), fair);
	horizon = mix(horizon, rim, twilight());
	horizon *= 1.0 - 0.36*squall - 0.19*anomaly;
	return mix(horizon, squall_horizon(ray), squall_daylight(squall));
}

vec3 horizon_light(vec3 ray, float squall, float anomaly) {
	vec3 painted = painted_horizon(ray, squall, anomaly);
	if (!physical_atmosphere()) { return painted; }
	vec3 horizon = normalize(vec3(ray.x, 0.001, ray.z));
	float open = (1.0 - 0.70 * squall) * (1.0 - 0.78 * anomaly);
	return mix(painted, physical_sky_radiance(horizon), open);
}

vec3 twilight_sky(vec3 ray, vec3 rim) {
	float height = max(ray.y, 0.0);
	float facing = sunward_horizon(ray);
	float rim_light = smoothstep(-0.16, 0.015, solar_direction.y);
	vec3 sunlit_haze = mix_solar_palette(vec3(0.69, 0.41, 0.38), vec3(0.83, 0.52, 0.27), sunset_weight());
	sunlit_haze = mix(vec3(0.37, 0.15, 0.235), sunlit_haze, rim_light);
	vec3 haze = mix_solar_palette(vec3(0.21, 0.16, 0.27), sunlit_haze, facing * facing);
	vec3 marine_blue = mix(vec3(0.071, 0.115, 0.191), vec3(0.113, 0.183, 0.238), facing);
	vec3 air = mix(rim, haze, smoothstep(0.0, 0.095, height));
	air = mix(air, marine_blue, smoothstep(0.045, 0.32, height));
	return mix(air, vec3(0.022, 0.047, 0.102), smoothstep(0.18, 0.68, height));
}

vec3 painted_atmosphere(vec3 ray, float storm, float calm) {
	float day = sky_daylight();
	float height = max(ray.y, 0.0);
	float fair = (1.0 - storm) * (1.0 - calm);
	vec3 rim = painted_horizon(ray, storm, calm);
	vec3 zenith = mix(vec3(0.0028, 0.006, 0.017), vec3(0.035, 0.12, 0.28), day);
	zenith = mix(zenith, OVERCAST_ZENITH_BASE * (0.12 + 0.88 * day), storm * 0.85);
	zenith = mix(zenith, vec3(0.091, 0.173, 0.19) * (0.10 + 0.90 * day), calm * 0.79);
	zenith = mix(zenith, OVERCAST_DAY_ZENITH, squall_daylight(storm));
	// Tighten the overcast vertical falloff so luminous horizon mist stays low beneath the dark slate ceiling.
	float horizon_falloff = mix(FAIR_HORIZON_FALLOFF, OVERCAST_HORIZON_FALLOFF, storm);
	vec3 air = mix(zenith, rim, exp(-height * horizon_falloff));
	vec3 day_sky = mix(vec3(0.041, 0.111, 0.225), vec3(0.176, 0.298, 0.40), exp(-height * 3.1));
	day_sky = mix(day_sky, rim, exp(-height * 9.5));
	air = mix(air, day_sky, fair * day);
	return mix(air, twilight_sky(ray, rim), fair * twilight());
}

vec3 maritime_atmosphere(vec3 ray, float storm, float calm) {
	vec3 painted = painted_atmosphere(ray, storm, calm);
	// Clear sea air is most chromatic across the sun, and whitens toward the
	// sea line and the forward-scattering aureole.
	float day = smoothstep(0.08, 0.50, solar_direction.y) * (1.0 - storm) * (1.0 - calm);
	float high = smoothstep(0.0, 0.25, ray.y);
	float away = 1.0 - smoothstep(0.65, 0.98, dot(ray, solar_direction));
	vec3 chroma = mix(vec3(0.50, 0.82, 1.0), vec3(0.09, 0.60, 0.90), high);
	vec3 sky_filter = mix(vec3(1.0), chroma, day * away);
	if (!physical_atmosphere()) { return painted * sky_filter; }
	float open = (1.0 - 0.70 * storm) * (1.0 - 0.78 * calm);
	float above_sea = smoothstep(-0.025, 0.001, ray.y);
	vec3 sky = physical_sky_radiance(ray) + antisolar_twilight(ray, storm, calm);
	vec3 low_light = vec3(0.0028, 0.006, 0.017) * (1.0 - sky_daylight());
	return mix(painted, max(sky, low_light), open * above_sea) * sky_filter;
}
