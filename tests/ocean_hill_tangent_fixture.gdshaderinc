// A known smooth surface isolates frame differentiation from errors of the FFT and hill lattices.
#define WATCHER_OCEAN_HILL_FIELD
uniform bool hill_surface_active = true;
uniform int hill_view_mode = 0;
uniform vec4 hill_wave_controls = vec4(1.3, 1.35, 1.2, 0.56);
uniform vec4 hill_optical_controls = vec4(0.43, 1.0, 1.0, 0.25);
uniform vec4 hill_chart_axes = vec4(1.0, 0.0, 0.0, 1.0);
uniform float hill_coastal_fade = 80.0;

vec2 ocean_hill_chart_position(vec2 q) { return q; }

vec3 ocean_hill_coast_mask(vec2 q, float width) {
	vec2 direction = vec2(0.6, 0.8) / width;
	float t = clamp(0.5 + dot(q, direction), 0.0, 1.0);
	return vec3(t * t * (3.0 - 2.0 * t), 6.0 * t * (1.0 - t) * direction);
}

vec4 ocean_hill_sample(vec2 q) {
	vec2 k0 = vec2(0.042, 0.025), k1 = vec2(-0.019, 0.038);
	float p = dot(q, k0), s = dot(q, k1);
	vec2 gradient = 7.0 * cos(p) * k0 - 2.0 * sin(s) * k1;
	return vec4(7.0 * sin(p) + 2.0 * cos(s), gradient, 0.0);
}

float swell_grid_span_at(vec2 q) { return 0.22; }
#include "res://world/weather/hills/ocean_hill_coupling.gdshaderinc"

vec3 orbit_wave(vec2 q, out vec2 gradient, out mat2 mapping) {
	vec2 k = vec2(0.13, -0.19) * hill_fft_frequency();
	float p = dot(q, k);
	vec2 orbit = -normalize(k) * 0.67;
	vec2 slope = orbit * cos(p);
	gradient = -1.6 * sin(p) * k;
	mapping = mat2(1.0) + mat2(slope * k.x, slope * k.y);
	return vec3(orbit.x * sin(p), 1.6 * cos(p), orbit.y * sin(p));
}

vec3 final_point(vec2 q) {
	vec2 slope;
	mat2 mapping;
	return vec3(q.x, 0.0, q.y) + ocean_hill_orbit(q, orbit_wave(q, slope, mapping), 1.0);
}
