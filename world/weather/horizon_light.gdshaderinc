uniform vec3 solar_direction = vec3(0.0, 0.358, 0.934);

#include "res://world/weather/atmosphere/appearance.gdshaderinc"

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
	float facing = max(dot(ray.xz, solar_direction.xz), 0.0);
	return facing * facing;
}

float squall_daylight(float squall) {
	return squall * smoothstep(0.0, 0.12, solar_direction.y);
}

vec3 squall_horizon(vec3 ray) {
	const vec3 rain_shadow = vec3(0.026, 0.044, 0.051);
	const vec3 sunlit_mist = vec3(1.65, 1.43, 0.99);
	// Forward scattering lights the low air beneath the deck over the sunward sea.
	float facing = sunward_horizon(ray);
	float lobe = facing * facing;
	return mix(rain_shadow, sunlit_mist, lobe * lobe);
}

vec3 twilight_horizon(float facing) {
	vec3 solar_rim = mix_solar_palette(vec3(1.10, 0.27, 0.17), vec3(1.52, 0.30, 0.033), sunset_weight());
	float rim_light = smoothstep(-0.16, 0.015, solar_direction.y);
	solar_rim = mix(vec3(0.47, 0.103, 0.14), solar_rim, rim_light);
	return mix_solar_palette(vec3(0.145, 0.175, 0.245), solar_rim, facing);
}

vec3 painted_horizon(vec3 ray, float squall, float anomaly) {
	float fair = (1.0 - squall) * (1.0 - anomaly);
	vec3 horizon = mix(vec3(0.024, 0.040, 0.063), vec3(0.49, 0.58, 0.63), sky_daylight());
	vec3 rim = mix(vec3(0.156, 0.204, 0.25), twilight_horizon(sunward_horizon(ray)), fair);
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
	vec3 sunlit_haze = mix_solar_palette(vec3(0.73, 0.35, 0.38), vec3(1.02, 0.51, 0.095), sunset_weight());
	sunlit_haze = mix(vec3(0.37, 0.15, 0.235), sunlit_haze, rim_light);
	vec3 haze = mix_solar_palette(vec3(0.285, 0.205, 0.33), sunlit_haze, facing);
	vec3 marine_blue = mix(vec3(0.065, 0.12, 0.26), vec3(0.022, 0.195, 0.35), facing);
	vec3 air = mix(rim, haze, smoothstep(0.0, 0.095, height));
	air = mix(air, marine_blue, smoothstep(0.045, 0.32, height));
	return mix(air, vec3(0.004, 0.030, 0.13), smoothstep(0.18, 0.68, height));
}

vec3 painted_atmosphere(vec3 ray, float storm, float calm) {
	float day = sky_daylight();
	float height = max(ray.y, 0.0);
	float fair = (1.0 - storm) * (1.0 - calm);
	vec3 rim = painted_horizon(ray, storm, calm);
	vec3 zenith = mix(vec3(0.0028, 0.006, 0.017), vec3(0.035, 0.12, 0.28), day);
	zenith = mix(zenith, vec3(0.09, 0.125, 0.16) * (0.12 + 0.88 * day), storm * 0.85);
	zenith = mix(zenith, vec3(0.091, 0.173, 0.19) * (0.10 + 0.90 * day), calm * 0.79);
	zenith = mix(zenith, vec3(0.036, 0.061, 0.071), squall_daylight(storm));
	vec3 air = mix(zenith, rim, exp(-height * 6.4));
	vec3 day_sky = mix(vec3(0.022, 0.097, 0.285), vec3(0.11, 0.34, 0.56), exp(-height * 3.1));
	day_sky = mix(day_sky, rim, exp(-height * 9.5));
	air = mix(air, day_sky, fair * day);
	return mix(air, twilight_sky(ray, rim), fair * twilight());
}

vec3 maritime_atmosphere(vec3 ray, float storm, float calm) {
	vec3 painted = painted_atmosphere(ray, storm, calm);
	if (!physical_atmosphere()) { return painted; }
	float open = (1.0 - 0.70 * storm) * (1.0 - 0.78 * calm);
	float above_sea = smoothstep(-0.025, 0.001, ray.y);
	vec3 sky = physical_sky_radiance(ray) + antisolar_twilight(ray, storm, calm);
	vec3 low_light = vec3(0.0028, 0.006, 0.017) * (1.0 - sky_daylight());
	return mix(painted, max(sky, low_light), open * above_sea);
}
