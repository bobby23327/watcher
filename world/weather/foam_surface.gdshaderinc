#include "res://world/weather/ocean_surface.gdshaderinc"

struct FoamSurface {
	vec2 source;
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	float grid_span;
	float local_crest_m;
	vec4 band_compression;
};

FoamSurface foam_surface_at(vec2 p, out vec2 orbit_at_grid_point) {
	const int INVERSE_STEPS = 3;
	const float PARCEL_TOLERANCE_M = 0.012;
	FoamSurface surface;
	surface.source = p;
	float attenuation = 1.0;
	orbit_at_grid_point = vec2(0.0);
	for (int i = 0; i < INVERSE_STEPS; i++) {
		surface.grid_span = swell_grid_span_at(surface.source);
		attenuation = sample_swell_orbits_banded_at(surface.source, surface.grid_span, wave_clock,
				surface.displacement, surface.gradient, surface.mapping, surface.band_compression);
		if (i == 0) orbit_at_grid_point = surface.displacement.xz;
		vec2 residual = surface.source + surface.displacement.xz - p;
		if (i == INVERSE_STEPS - 1 || dot(residual, residual) < PARCEL_TOLERANCE_M * PARCEL_TOLERANCE_M) break;
		surface.source -= ocean_parcel_step(surface.mapping, residual);
	}
	surface.local_crest_m = apply_local_surface(surface.source, attenuation, wave_clock,
			surface.mapping, surface.displacement, surface.gradient);
	return surface;
}

float surface_breaking(FoamSurface surface, float depth_m) {
	vec2 slope = ocean_world_gradient(surface.mapping, surface.gradient);
	float instability = swell_breaking_weight(surface.displacement.y, 1.0 - determinant(surface.mapping), slope, depth_m);
	return crest_front_breaking(surface.source, instability);
}
