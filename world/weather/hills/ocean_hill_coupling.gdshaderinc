#ifndef OCEAN_HILL_COUPLING
#define OCEAN_HILL_COUPLING
#include "res://world/weather/hills/ocean_hill_field.gdshaderinc"

const float HILL_REFERENCE_HEIGHT_M = 8.0;
const float HILL_VALLEY_LIMIT = 0.45;
const float HILL_MAX_VALLEY_WAVE_LOSS = 0.05;
const float HILL_CURVATURE_STEP_M = 0.5;

bool hill_macro_only() { return hill_view_mode == 1; }
float hill_fft_frequency() { return hill_surface_active ? hill_wave_controls.z : 1.0; }
vec3 hill_wave_control_mask(vec2 source) {
	if (!hill_surface_active) return vec3(0.0);
	if (all(equal(hill_wave_controls.xyz, vec3(1.0))) && hill_optical_controls.y == 1.0) return vec3(1.0, 0.0, 0.0);
	vec3 coast = ocean_hill_coast_mask(ocean_hill_chart_position(source), hill_coastal_fade);
	return vec3(coast.x, dot(hill_chart_axes.xz, coast.yz), dot(hill_chart_axes.yw, coast.yz));
}

float hill_foam_threshold(vec2 source) {
	if (!hill_surface_active || hill_optical_controls.y == 1.0) return 1.0;
	return mix(1.0, hill_optical_controls.y, hill_wave_control_mask(source).x);
}

float hill_footprint_coverage(float span) {
	// Keep broad rolling hills visible into the mid-far sea while fading before horizon grid aliasing.
	return 1.0 - smoothstep(56.0, 190.0, span);
}

vec4 hill_at_footprint(vec2 source, float span) {
	float coverage = hill_footprint_coverage(span);
	if (!hill_surface_active || coverage == 0.0) return vec4(0.0);
	return ocean_hill_sample(source) * coverage;
}

struct HillWaveFrame {
	vec3 normal;
	vec3 vertical;
	float amplitude;
	float horizontal;
	vec2 amplitude_gradient;
	vec2 horizontal_gradient;
};

HillWaveFrame hill_wave_frame(vec4 hill, vec3 coast) {
	float coupling = hill_wave_controls.w;
	float valley_limit = coupling * HILL_VALLEY_LIMIT > HILL_MAX_VALLEY_WAVE_LOSS
		? HILL_MAX_VALLEY_WAVE_LOSS / coupling : HILL_VALLEY_LIMIT;
	float limit = hill.x >= 0.0 ? 1.0 : valley_limit;
	float h = hill.x / limit;
	float inverse_length = inversesqrt(HILL_REFERENCE_HEIGHT_M * HILL_REFERENCE_HEIGHT_M + h * h);
	float gain = 1.0 + coupling * hill.x * inverse_length;
	float derivative = HILL_REFERENCE_HEIGHT_M * HILL_REFERENCE_HEIGHT_M * inverse_length * inverse_length * inverse_length;
	vec2 gain_gradient = coupling * derivative * hill.yz;
	float base_amplitude = mix(1.0, hill_wave_controls.x, coast.x);
	float steepness = mix(1.0, hill_wave_controls.y, coast.x);
	float amplitude = base_amplitude * gain;
	vec2 amplitude_gradient = base_amplitude * gain_gradient + gain * (hill_wave_controls.x - 1.0) * coast.yz;
	vec3 normal = normalize(vec3(-hill.y, 1.0, -hill.z));
	vec3 vertical = mix(vec3(0.0, 1.0, 0.0), normal, hill_optical_controls.x);
	float orbit = amplitude * steepness;
	vec2 orbit_gradient = steepness * amplitude_gradient + amplitude * (hill_wave_controls.y - 1.0) * coast.yz;
	return HillWaveFrame(normal, vertical, amplitude, orbit * gain, amplitude_gradient, gain * orbit_gradient + orbit * gain_gradient);
}

vec3 hill_displacement(vec4 hill, HillWaveFrame frame, vec3 wave) {
	vec3 horizontal = frame.horizontal * vec3(wave.x, 0.0, wave.z);
	return vec3(0.0, hill.x, 0.0) + horizontal + frame.vertical * (frame.amplitude * wave.y);
}

vec3 ocean_hill_orbit(vec2 source, vec3 wave, float transmission) {
	wave *= transmission;
	if (!hill_surface_active && !hill_macro_only()) return wave;
	vec4 hill = hill_at_footprint(source, swell_grid_span_at(source)) * transmission;
	if (hill_macro_only()) return vec3(0.0, hill.x, 0.0);
	return hill_displacement(hill, hill_wave_frame(hill, hill_wave_control_mask(source)), wave);
}

vec3 hill_normal_derivative(vec3 normal, vec2 slope_derivative) {
	vec3 direction = vec3(-slope_derivative.x, 0.0, -slope_derivative.y);
	return (direction - normal * dot(normal, direction)) * normal.y;
}

vec3 hill_vertical_derivative(vec3 normal_derivative, HillWaveFrame frame, float amplitude_gradient) {
	return frame.vertical * amplitude_gradient + normal_derivative * (frame.amplitude * hill_optical_controls.x);
}

void couple_hill_wave(HillWaveFrame frame, vec3 vertical, vec3 dx, vec3 dz,
		inout vec3 wave, inout vec2 slope, inout mat2 mapping) {
	mapping = mat2(1.0) + frame.horizontal * (mapping - mat2(1.0));
	mapping[0] += wave.xz * frame.horizontal_gradient.x + vertical.xz * slope.x + wave.y * dx.xz;
	mapping[1] += wave.xz * frame.horizontal_gradient.y + vertical.xz * slope.y + wave.y * dz.xz;
	slope = vertical.y * slope + wave.y * vec2(dx.y, dz.y);
	wave = frame.horizontal * vec3(wave.x, 0.0, wave.z) + vertical * wave.y;
}

void couple_hill_tangents(vec4 hill, HillWaveFrame frame, vec3 normal_dx, vec3 normal_dz,
		inout vec3 wave, inout vec2 slope, inout mat2 mapping, inout vec3 short_form) {
	vec3 dx = hill_vertical_derivative(normal_dx, frame, frame.amplitude_gradient.x);
	vec3 dz = hill_vertical_derivative(normal_dz, frame, frame.amplitude_gradient.y);
	vec3 vertical = frame.vertical * frame.amplitude;
	short_form = vec3(vertical.y * short_form.xy + short_form.z * vec2(dx.y, dz.y), vertical.y * short_form.z);
	couple_hill_wave(frame, vertical, dx, dz, wave, slope, mapping);
	slope += hill.yz;
	wave.y += hill.x;
}

void hill_normal_derivatives(vec2 source, float span, vec4 hill, vec3 normal, out vec3 dx, out vec3 dz) {
	vec2 step_m = vec2(HILL_CURVATURE_STEP_M, 0.0);
	dx = hill_normal_derivative(normal, (hill_at_footprint(source + step_m, span).yz - hill.yz) / step_m.x);
	dz = hill_normal_derivative(normal, (hill_at_footprint(source + step_m.yx, span).yz - hill.yz) / step_m.x);
}

void couple_hill_surface(vec2 source, float span, vec4 hill, HillWaveFrame frame, inout vec3 wave, inout vec2 slope,
		inout mat2 mapping, inout vec3 short_form) {
	vec3 dx = vec3(0.0), dz = vec3(0.0);
	if (hill_optical_controls.x > 0.0 && wave.y != 0.0 && any(notEqual(hill.xyz, vec3(0.0))))
		hill_normal_derivatives(source, span, hill, frame.normal, dx, dz);
	couple_hill_tangents(hill, frame, dx, dz, wave, slope, mapping, short_form);
}

float hill_foam_gain(vec4 hill, vec2 wind) {
	if (!hill_surface_active) return 1.0;
	float crest = max(hill.w, smoothstep(0.0, HILL_REFERENCE_HEIGHT_M, hill.x));
	float upwind = smoothstep(0.02, 0.26, -dot(hill.yz, wind));
	return 1.0 + hill_wave_controls.w * crest * (0.65 + 0.85 * upwind);
}
#endif
