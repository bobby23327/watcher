#include "res://world/weather/swell_dynamics.gdshaderinc"
#include "res://world/weather/fft_sampling.gdshaderinc"
#include "res://world/weather/wave_particles.gdshaderinc"

vec3 mesh_fft_displacement(vec2 parcel, float clock, float choppiness) {
	vec3 orbit;
	vec2 slope;
	mat2 mapping;
	vec4 compression;
	sample_fft_orbits(parcel, swell_grid_span_at(parcel), clock, choppiness, 1.0, false, orbit, slope, mapping, compression);
	return orbit;
}

float coastal_mesh_incident_height(vec2 point, float clock, float choppiness, float tide_level, float offshore_rise) {
	vec3 orbit = mesh_fft_displacement(point, clock, choppiness);
	if (choppiness > 0.0) orbit = mesh_fft_displacement(point - orbit.xz, clock, choppiness);
	return tide_level + offshore_rise * coastal_bed_sample(point).b + orbit.y + particle_wave_surface(point, clock).x;
}
