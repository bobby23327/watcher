// A material used without a published displacement interval draws the complete lattice.
uniform vec3 fft_displacement_bound = vec3(-1.0);
uniform vec2 hill_displacement_bound = vec2(0.0);

bool ocean_grid_overlaps_shore(vec2 point, vec2 reach) {
	if (particle_wave_gain > 0.0) {
		float edge = 0.5 * PARTICLE_CELL_METERS * float(textureSize(particle_wave_field, 0).x);
		if (all(lessThanEqual(abs(point), reach + vec2(edge)))) return true;
	}
	if (shore_backwash_grid.x > 0.0) {
		vec2 uv = point * shore_backwash_grid.xy + shore_backwash_grid.zw;
		vec2 padded = reach * abs(shore_backwash_grid.xy);
		if (all(greaterThanEqual(uv, -padded)) && all(lessThanEqual(uv, 1.0 + padded))) return true;
	}
	return false;
}

bool ocean_surface_outside_view(vec2 source, float edge, mat4 local_to_clip) {
	if (any(lessThan(fft_displacement_bound, vec3(0.0)))) return false;
	float numerical_pad = max(0.02, 0.000002 * max(abs(source.x), abs(source.y)));
	vec2 reach = vec2(edge + numerical_pad + hill_displacement_bound.y) + fft_displacement_bound.xz * orbital_steepness;
	float event_height = whirlpool_vertical_bound + rogue_wave_vertical_bound;
	if (ring_wave_count > 0) {
		reach += ring_wave_boost_bound * (hill_displacement_bound.y + fft_displacement_bound.xz * orbital_steepness);
		event_height += ring_wave_vertical_bound + ring_wave_boost_bound * (fft_displacement_bound.y + hill_displacement_bound.x);
	}
	if (ocean_grid_overlaps_shore(source, reach)) return false;
	float bottom = min(u_TideLevel, u_WaveEnvelope);
	float top = max(u_TideLevel + offshore_rise_m, u_WaveEnvelope);
	if (maritime_far_sea_enabled) {
		float outer_km = length(abs(source - voyage_grid_center) + reach) * 0.001;
		bottom -= 1000.0 * maritime_sea_drop_km(outer_km);
	}
	const float MAX_ROCK_CLIMB_M = 0.074;
	float vertical = 0.5 * (top - bottom) + fft_displacement_bound.y + hill_displacement_bound.x + event_height + MAX_ROCK_CLIMB_M + numerical_pad;
	vec4 center = local_to_clip * vec4(source.x, 0.5 * (top + bottom), source.y, 1.0);
	vec4 margin = abs(local_to_clip[0]) * reach.x + abs(local_to_clip[1]) * vertical + abs(local_to_clip[2]) * reach.y;
	// Each eye uses its own clip transform. Includes every real adjacent triangle, including those crossing the near plane.
	return any(greaterThan(abs(center.xy), vec2(center.w + margin.w) + margin.xy));
}

bool ocean_grid_outside_view(vec2 grid_uv, vec2 source, mat4 local_to_clip) {
	// The reference grid's derivative bounds the outer edge and the tapered anchor.
	float outer = min(1.0, max(abs(grid_uv.x), abs(grid_uv.y)) + 1.0 / swell_grid_half_intervals);
	return ocean_surface_outside_view(source, swell_grid_span(outer) + 0.5 * swell_grid_cell_m, local_to_clip);
}
