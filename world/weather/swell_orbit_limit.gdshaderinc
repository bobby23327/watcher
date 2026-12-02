// The winding margin also covers the small change in pitch in the grid anchor transition.
const float OCEAN_ORBIT_EDGE_BUDGET = 0.45;
const float OCEAN_ORBIT_EDGE_KNEE = 0.30;
const float OCEAN_ORBIT_LOAD_SMOOTHING = 0.01;

vec2 inward_ocean_pitch(float coordinate, SwellGridProfile grid) {
	float radius = abs(coordinate);
	if (radius <= grid.radii.x) return vec2(swell_grid_cell_m, 0.0);
	vec2 pitch = swell_grid_pitch_at_radius(radius, grid);
	vec2 inward = swell_grid_pitch_at_radius(max(0.0, radius - pitch.x), grid);
	return vec2(inward.x, sign(coordinate) * inward.y * (1.0 - pitch.y));
}

struct OceanOrbitLimit {
	float scale;
	vec2 orbit_gradient;
	vec2 source_gradient;
};

OceanOrbitLimit ocean_orbit_limit_at_pitch(vec2 orbit, vec2 pitch, vec2 pitch_gradient) {
	vec2 inverse_edges = 1.0 / pitch;
	vec2 cells = orbit * inverse_edges;
	// The smooth absolute value is an upper bound and keeps the normal continuous across zero travel.
	vec2 magnitude = sqrt(cells * cells + OCEAN_ORBIT_LOAD_SMOOTHING * OCEAN_ORBIT_LOAD_SMOOTHING);
	float load = magnitude.x + magnitude.y;
	if (load <= OCEAN_ORBIT_EDGE_KNEE) return OceanOrbitLimit(1.0, vec2(0.0), vec2(0.0));
	const float SHOULDER = OCEAN_ORBIT_EDGE_BUDGET - OCEAN_ORBIT_EDGE_KNEE;
	float response = SHOULDER / (load - OCEAN_ORBIT_EDGE_KNEE + SHOULDER);
	float scale = (OCEAN_ORBIT_EDGE_BUDGET - SHOULDER * response) / load;
	float load_gradient = (response * response - scale) / load;
	vec2 derivative = load_gradient * cells / magnitude * inverse_edges;
	return OceanOrbitLimit(scale, derivative, -derivative * cells * pitch_gradient);
}

OceanOrbitLimit ocean_orbit_limit(vec2 source, vec2 orbit) {
	vec2 travel = abs(orbit);
	if (travel.x + travel.y <= (OCEAN_ORBIT_EDGE_KNEE - 2.0 * OCEAN_ORBIT_LOAD_SMOOTHING) * swell_grid_cell_m)
		return OceanOrbitLimit(1.0, vec2(0.0), vec2(0.0));
	SwellGridProfile grid = swell_grid_profile();
	vec2 relative = source - voyage_grid_center;
	vec2 pitch_x = inward_ocean_pitch(relative.x, grid), pitch_z = inward_ocean_pitch(relative.y, grid);
	return ocean_orbit_limit_at_pitch(orbit, vec2(pitch_x.x, pitch_z.x), vec2(pitch_x.y, pitch_z.y));
}

mat2 ocean_orbit_transport(OceanOrbitLimit limit, vec2 orbit) {
	return mat2(limit.scale) + outerProduct(orbit, limit.orbit_gradient);
}

void apply_ocean_orbit_limit(OceanOrbitLimit limit, inout vec3 displacement, inout mat2 mapping) {
	vec2 orbit = displacement.xz;
	if (limit.scale == 1.0) return;
	mapping = mat2(1.0) + ocean_orbit_transport(limit, orbit) * (mapping - mat2(1.0))
			+ outerProduct(orbit, limit.source_gradient);
	displacement.xz *= limit.scale;
}

void limit_surface_orbit(vec2 source, inout vec3 displacement, inout mat2 mapping) {
	apply_ocean_orbit_limit(ocean_orbit_limit(source, displacement.xz), displacement, mapping);
}
