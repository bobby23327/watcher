shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/atmosphere/optics.gdshaderinc"

uniform int atmosphere_pass : hint_enum("Transmittance", "Multiscatter", "SkyView", "AerialPerspective") = 0;
uniform sampler2D sunlight_table : repeat_disable, filter_linear;
uniform sampler2D multiply_scatter_table : repeat_disable, filter_linear;
uniform float observer_altitude_km = 0.002;
uniform float solar_cosine = 0.36;

const int ATM_TRANSMITTANCE_PASS = 0;
const int ATM_MULTISCATTER_PASS = 1;
const int ATM_SKY_PASS = 2;
const int ATM_TRANSMITTANCE_STEPS = 36;
const int ATM_MULTI_DIRECTIONS = 16;
const int ATM_MULTI_STEPS = 16;
const int ATM_SKY_STEPS = 32;

vec2 table_coordinates(vec2 pixel, ivec2 size) {
	return clamp((pixel - 0.5) / (vec2(size) - 1.0), 0.0, 1.0);
}

vec3 ray_from_angles(vec2 unit) {
	float zenith_cosine = atmosphere_unit_to_cosine(unit.y);
	float horizontal = sqrt(max(0.0, 1.0 - zenith_cosine * zenith_cosine));
	float azimuth = ATM_PI * unit.x;
	return vec3(horizontal * cos(azimuth), zenith_cosine, horizontal * sin(azimuth));
}

vec3 direction_to_sun(float cosine) {
	return vec3(sqrt(max(0.0, 1.0 - cosine * cosine)), cosine, 0.0);
}

vec3 compute_transmittance(float height, float cosine) {
	if (atmosphere_ground_distance(height, cosine) >= 0.0) { return vec3(0.0); }
	float span = atmosphere_exit_distance(height, cosine);
	vec3 optical_depth = vec3(0.0);
	for (int i = 0; i < ATM_TRANSMITTANCE_STEPS; i++) {
		float a = float(i) / float(ATM_TRANSMITTANCE_STEPS);
		float b = float(i + 1) / float(ATM_TRANSMITTANCE_STEPS);
		float start = span * a * a;
		float end = span * b * b;
		float altitude = atmosphere_height_along(height, cosine, 0.5 * (start + end));
		optical_depth += atmosphere_extinction(atmosphere_density(altitude)) * (end - start);
	}
	return exp(-optical_depth);
}

vec3 sun_transmittance(float height, float cosine) {
	if (atmosphere_ground_distance(height, cosine) >= 0.0) { return vec3(0.0); }
	return textureLod(sunlight_table, atmosphere_sun_uv(height, cosine, ATM_TRANSMITTANCE_SIZE), 0.0).rgb;
}

float local_solar_cosine(float height, vec3 direction, float sample_distance, vec3 sun) {
	vec3 normal = normalize(vec3(0.0, ATM_PLANET_KM + height, 0.0) + direction * sample_distance);
	return dot(normal, sun);
}

void accumulate_bounce(float height, vec3 sun, vec3 ray, inout vec3 radiance, inout vec3 feedback) {
	float span = atmosphere_path_distance(height, ray.y);
	vec3 transmission = vec3(1.0);
	for (int i = 0; i < ATM_MULTI_STEPS; i++) {
		float a = float(i) / float(ATM_MULTI_STEPS);
		float b = float(i + 1) / float(ATM_MULTI_STEPS);
		float start = span * a * a;
		float end = span * b * b;
		float mid = 0.5 * (start + end);
		float altitude = atmosphere_height_along(height, ray.y, mid);
		vec3 density = atmosphere_density(altitude);
		vec3 extinction = atmosphere_extinction(density);
		vec3 step_transmission = exp(-extinction * (end - start));
		vec3 segment = transmission * atmosphere_medium_integral(extinction, step_transmission);
		vec3 incoming = sun_transmittance(altitude, local_solar_cosine(height, ray, mid, sun));
		radiance += segment * incoming * atmosphere_direct_scatter(density, dot(ray, sun));
		feedback += segment * atmosphere_scatter_coefficient(density);
		transmission *= step_transmission;
	}
}

vec3 compute_multiscatter(float height, vec3 sun) {
	const float golden_angle = 2.39996323;
	const float feedback_limit = 0.90;
	vec3 radiance = vec3(0.0);
	vec3 feedback = vec3(0.0);
	for (int i = 0; i < ATM_MULTI_DIRECTIONS; i++) {
		float y = 2.0 * (float(i) + 0.5) / float(ATM_MULTI_DIRECTIONS) - 1.0;
		float azimuth = float(i) * golden_angle;
		float horizontal = sqrt(1.0 - y * y);
		vec3 ray = vec3(horizontal * cos(azimuth), y, horizontal * sin(azimuth));
		accumulate_bounce(height, sun, ray, radiance, feedback);
	}
	float weight = 1.0 / float(ATM_MULTI_DIRECTIONS);
	return radiance * weight / (vec3(1.0) - min(feedback * weight, vec3(feedback_limit)));
}

vec3 sunlight_source(float altitude, float solar_angle, vec3 density, float scatter_cosine) {
	vec3 incoming = sun_transmittance(altitude, solar_angle);
	vec3 secondary = textureLod(multiply_scatter_table,
			atmosphere_sun_uv(altitude, solar_angle, ATM_MULTISCATTER_SIZE), 0.0).rgb;
	return ATM_SUN_IRRADIANCE * (incoming * atmosphere_direct_scatter(density, scatter_cosine)
			+ secondary * atmosphere_scatter_coefficient(density));
}

vec4 evaluate_aerial(float height, vec3 ray, vec3 sun, float length_km) {
	float span = min(length_km, atmosphere_path_distance(height, ray.y));
	vec3 transmission = vec3(1.0);
	vec3 radiance = vec3(0.0);
	float scatter_cosine = dot(ray, sun);
	for (int i = 0; i < ATM_SKY_STEPS; i++) {
		float a = float(i) / float(ATM_SKY_STEPS);
		float b = float(i + 1) / float(ATM_SKY_STEPS);
		float start = span * a * a;
		float end = span * b * b;
		float mid = 0.5 * (start + end);
		float altitude = atmosphere_height_along(height, ray.y, mid);
		vec3 density = atmosphere_density(altitude);
		vec3 extinction = atmosphere_extinction(density);
		vec3 step_transmission = exp(-extinction * (end - start));
		vec3 source = sunlight_source(altitude, local_solar_cosine(height, ray, mid, sun), density, scatter_cosine);
		radiance += source * transmission * atmosphere_medium_integral(extinction, step_transmission);
		transmission *= step_transmission;
	}
	return vec4(radiance, dot(transmission, vec3(1.0 / 3.0)));
}

vec4 make_lookup(vec2 pixel) {
	if (atmosphere_pass <= ATM_MULTISCATTER_PASS) {
		ivec2 size = atmosphere_pass == ATM_TRANSMITTANCE_PASS ? ATM_TRANSMITTANCE_SIZE : ATM_MULTISCATTER_SIZE;
		vec2 angles = table_coordinates(pixel, size);
		float cosine = atmosphere_unit_to_cosine(angles.x);
		float height = clamp(ATM_TOP_KM * angles.y * angles.y, ATM_MIN_HEIGHT_KM, ATM_TOP_KM);
		if (atmosphere_pass == ATM_TRANSMITTANCE_PASS) { return vec4(compute_transmittance(height, cosine), 1.0); }
		return vec4(compute_multiscatter(height, direction_to_sun(cosine)), 1.0);
	}
	vec3 sun = direction_to_sun(solar_cosine);
	float height = max(observer_altitude_km, ATM_MIN_HEIGHT_KM);
	if (atmosphere_pass == ATM_SKY_PASS) {
		vec3 ray = ray_from_angles(table_coordinates(pixel, ATM_SKY_SIZE));
		return vec4(evaluate_aerial(height, ray, sun, atmosphere_path_distance(height, ray.y)).rgb, 1.0);
	}
	float slice = floor(pixel.y / float(ATM_AERIAL_ANGLE_SIZE.y));
	pixel.y -= slice * float(ATM_AERIAL_ANGLE_SIZE.y);
	vec3 ray = ray_from_angles(table_coordinates(pixel, ATM_AERIAL_ANGLE_SIZE));
	float depth = slice / float(ATM_AERIAL_SLICES - 1);
	return evaluate_aerial(height, ray, sun, ATM_AERIAL_REACH_KM * depth * depth);
}

void fragment() {
	COLOR = make_lookup(FRAGCOORD.xy);
}
