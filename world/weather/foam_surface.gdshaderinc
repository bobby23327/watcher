#include "res://world/weather/crest_breaking_surface.gdshaderinc"

// Standalone transport materials provide their own previous texture.
uniform bool has_previous_foam = true;

struct FoamSurface {
	vec2 source;
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	mat2 unrestricted_mapping;
	float grid_span;
	float local_crest_m;
	vec4 band_compression;
	vec4 hill;
};

const int FOAM_FIXED_POINT_STEPS = 3;
const int FOAM_NEWTON_STEPS = 9;
const float FOAM_PARCEL_TOLERANCE_M = 0.012;
const float HILL_WATERLINE_TOLERANCE_M = 0.00028;

FoamSurface foam_at_parcel(vec2 source, out float attenuation) {
	FoamSurface surface;
	surface.source = source;
	surface.grid_span = swell_grid_span_at(source);
	vec3 short_form;
	attenuation = sample_hill_swell_orbits(source, surface.grid_span, wave_clock,
			surface.displacement, surface.gradient, surface.mapping, surface.band_compression, short_form, surface.hill, surface.unrestricted_mapping);
	return surface;
}

bool needs_hill_inverse(vec2 point) {
	if (!hill_surface_active || hill_macro_only()) return false;
	if (any(notEqual(hill_wave_controls.xyz, vec3(1.0)))) return hill_wave_control_mask(point).x > 0.0;
	return any(notEqual(hill_at_footprint(point, swell_grid_span_at(point)).xyz, vec3(0.0)));
}

vec2 hill_foam_orbit(vec2 source) {
	vec3 coast = hill_wave_control_mask(source);
	vec3 fft = mesh_fft_displacement_at_frequency(source, orbital_steepness, hill_fft_frequency(), coast);
	return limit_coupled_orbit(source, tide_wave_at_source(source) * fft).xz;
}

vec2 hill_foam_initial_source(vec2 point, out vec2 grid_orbit, out vec2 best_source, out float best_error) {
	// Match the boat's first fixed-point steps to select the same sheet at a sharp, nearly folded crest.
	vec2 source = point;
	best_source = point;
	best_error = 1e20;
	grid_orbit = vec2(0.0);
	for (int i = 0; i < FOAM_FIXED_POINT_STEPS; i++) {
		vec2 orbit = hill_foam_orbit(source);
		if (i == 0) grid_orbit = orbit;
		vec2 residual = source + orbit - point;
		float error = dot(residual, residual);
		if (error < best_error) { best_error = error; best_source = source; }
		if (error <= HILL_WATERLINE_TOLERANCE_M * HILL_WATERLINE_TOLERANCE_M) break;
		source -= residual;
	}
	return source;
}

FoamSurface foam_surface_at(vec2 point, out vec2 orbit_at_grid_point) {
	bool resolve_hill = needs_hill_inverse(point);
	vec2 source = point, initial_best = point;
	float initial_error = 1e20, best_error = 1e20, attenuation = 1.0, best_attenuation = 1.0;
	orbit_at_grid_point = vec2(0.0);
	if (resolve_hill) source = hill_foam_initial_source(point, orbit_at_grid_point, initial_best, initial_error);
	int steps = resolve_hill ? FOAM_NEWTON_STEPS : FOAM_FIXED_POINT_STEPS;
	float tolerance = resolve_hill ? HILL_WATERLINE_TOLERANCE_M : FOAM_PARCEL_TOLERANCE_M;
	FoamSurface best;
	for (int i = 0; i < steps; i++) {
		FoamSurface surface = foam_at_parcel(source, attenuation);
		if (!resolve_hill && i == 0) orbit_at_grid_point = surface.displacement.xz;
		vec2 residual = source + surface.displacement.xz - point;
		float error = dot(residual, residual);
		if (!resolve_hill || error < best_error) { best = surface; best_error = error; best_attenuation = attenuation; }
		if (error <= tolerance * tolerance) break;
		source -= ocean_parcel_step(surface.mapping, residual);
	}
	if (resolve_hill && initial_error < best_error)
		best = foam_at_parcel(initial_best, best_attenuation);
	best.local_crest_m = apply_local_surface(best.source, best_attenuation, wave_clock,
			best.mapping, best.displacement, best.gradient);
	return best;
}

float surface_breaking(FoamSurface surface, float depth_m) {
	float instability = parcel_breaking_weight(surface.source, surface.hill, surface.displacement.y, surface.unrestricted_mapping, surface.gradient, depth_m);
	return crest_front_breaking(surface.source, instability);
}
