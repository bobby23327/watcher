#include "res://world/weather/swell_dynamics.gdshaderinc"
#include "res://world/weather/fft_sampling.gdshaderinc"
#include "res://world/weather/wave_particles.gdshaderinc"

vec3 mesh_fft_displacement_at_frequency(vec2 parcel, float clock, float choppiness, float wind_frequency, vec3 coast) {
	vec3 orbit;
	vec2 slope;
	mat2 mapping;
	vec4 compression;
	vec3 short_form;
	vec4 curvature;
	sample_fft_orbits_with_short_form(parcel, swell_grid_span_at(parcel), clock, choppiness, 1.0, wind_frequency, coast,
			FFT_NOMINAL_WIND_GAINS, false, orbit, slope, mapping, compression, short_form, curvature);
	return orbit;
}

vec3 mesh_fft_displacement_at_frequency(vec2 parcel, float clock, float choppiness, float wind_frequency) {
	return mesh_fft_displacement_at_frequency(parcel, clock, choppiness, wind_frequency, vec3(1.0, 0.0, 0.0));
}

vec3 mesh_fft_displacement(vec2 parcel, float clock, float choppiness) {
	return mesh_fft_displacement_at_frequency(parcel, clock, choppiness, 1.0);
}

float coastal_mesh_incident_height(vec2 point, float clock, float choppiness, float tide_level, float offshore_rise) {
	vec3 orbit = mesh_fft_displacement(point, clock, choppiness);
	if (choppiness > 0.0) orbit = mesh_fft_displacement(point - orbit.xz, clock, choppiness);
	return tide_level + offshore_rise * coastal_bed_sample(point).b + orbit.y + particle_wave_surface(point, clock).x;
}
