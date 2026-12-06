// Each band specifies its budget, soft knee and minimum offshore pitch in metres.
const vec3 OCEAN_SWELL_ORBIT = vec3(0.27, 0.18, 5.8);
const vec3 OCEAN_WIND_ORBIT = vec3(0.10, 0.07, 1.8);
const vec3 OCEAN_DETAIL_ORBIT = vec3(0.08, 0.05, 0.0);
const vec2 OCEAN_COMBINED_ORBIT = vec2(0.45, 0.30);
const float OCEAN_ORBIT_LOAD_SMOOTHING = 0.01;
const float OCEAN_ORBIT_FLOOR_BLEND_M = 0.10;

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

struct OceanOrbitPitch {
	vec2 edges;
	mat2 gradient;
};

OceanOrbitPitch ocean_surface_orbit_pitch(vec2 source, float uniform_pitch) {
	if (uniform_pitch > 0.0) return OceanOrbitPitch(vec2(uniform_pitch), mat2(0.0));
	SwellGridProfile grid = swell_grid_profile();
	vec2 relative = source - voyage_grid_center;
	vec2 pitch_x = inward_ocean_pitch(relative.x, grid), pitch_z = inward_ocean_pitch(relative.y, grid);
	return OceanOrbitPitch(vec2(pitch_x.x, pitch_z.x), mat2(vec2(pitch_x.y, 0.0), vec2(0.0, pitch_z.y)));
}

bool ocean_orbit_unrestricted(vec2 orbit, float pitch, float knee) {
	vec2 travel = abs(orbit);
	return travel.x + travel.y <= (knee - 2.0 * OCEAN_ORBIT_LOAD_SMOOTHING) * pitch;
}

OceanOrbitPitch ocean_orbit_pitch_with_floor(OceanOrbitPitch pitch, float floor_m, vec3 open_water) {
	float floor_pitch = floor_m * open_water.x;
	if (floor_pitch <= min(pitch.edges.x, pitch.edges.y)) return pitch;
	vec2 extra = max(vec2(0.0), floor_pitch - pitch.edges);
	vec2 t = min(extra / OCEAN_ORBIT_FLOOR_BLEND_M, vec2(1.0));
	// Join the floor with continuous derivatives without increasing the budget above max(pitch, floor).
	vec2 floor_derivative = t * (4.0 - 3.0 * t);
	vec2 floor_gradient = floor_m * open_water.yz;
	return OceanOrbitPitch(pitch.edges + extra * (t * (2.0 - t)), mat2(
			mix(pitch.gradient[0], vec2(floor_gradient.x), floor_derivative),
			mix(pitch.gradient[1], vec2(floor_gradient.y), floor_derivative)));
}

OceanOrbitLimit ocean_orbit_limit_at_pitch(vec2 orbit, OceanOrbitPitch pitch, vec2 budget) {
	vec2 inverse_edges = 1.0 / pitch.edges;
	vec2 cells = orbit * inverse_edges;
	// The smooth absolute value is an upper bound and keeps the normal continuous across zero travel.
	vec2 magnitude = sqrt(cells * cells + OCEAN_ORBIT_LOAD_SMOOTHING * OCEAN_ORBIT_LOAD_SMOOTHING);
	float load = magnitude.x + magnitude.y;
	if (load <= budget.y) return OceanOrbitLimit(1.0, vec2(0.0), vec2(0.0));
	float shoulder = budget.x - budget.y;
	float response = shoulder / (load - budget.y + shoulder);
	float scale = (budget.x - shoulder * response) / load;
	float load_gradient = (response * response - scale) / load;
	vec2 derivative = load_gradient * cells / magnitude * inverse_edges;
	return OceanOrbitLimit(scale, derivative, transpose(pitch.gradient) * (-derivative * cells));
}

OceanOrbitLimit ocean_orbit_limit(vec2 source, vec2 orbit) {
	if (ocean_orbit_unrestricted(orbit, swell_grid_cell_m, OCEAN_COMBINED_ORBIT.y))
		return OceanOrbitLimit(1.0, vec2(0.0), vec2(0.0));
	return ocean_orbit_limit_at_pitch(orbit, ocean_surface_orbit_pitch(source, 0.0), OCEAN_COMBINED_ORBIT);
}

mat2 ocean_orbit_transport(OceanOrbitLimit limit, vec2 orbit) {
	return mat2(limit.scale) + outerProduct(orbit, limit.orbit_gradient);
}

struct LimitedOceanOrbit {
	vec2 travel;
	mat2 deformation;
	mat2 response;
};

LimitedOceanOrbit limit_ocean_orbit_band(WaveOrbitBand band, OceanOrbitPitch pitch, vec3 open_water, vec3 budget) {
	vec2 orbit = band.displacement.xz;
	mat2 deformation = band.mapping - mat2(1.0);
	if (ocean_orbit_unrestricted(orbit, min(pitch.edges.x, pitch.edges.y), budget.y))
		return LimitedOceanOrbit(orbit, deformation, mat2(1.0));
	OceanOrbitLimit limit = ocean_orbit_limit_at_pitch(orbit, ocean_orbit_pitch_with_floor(pitch, budget.z, open_water), budget.xy);
	mat2 response = ocean_orbit_transport(limit, orbit);
	return LimitedOceanOrbit(orbit * limit.scale, response * deformation + outerProduct(orbit, limit.source_gradient), response);
}

void limit_surface_orbit(vec2 source, float uniform_pitch, vec3 open_water, BandedWaveOrbit bands, vec3 normal_projection,
		out vec2 travel, out mat2 mapping, out mat2 hill_response) {
	float minimum_pitch = uniform_pitch > 0.0 ? uniform_pitch : swell_grid_cell_m;
	if (ocean_orbit_unrestricted(bands.swell.displacement.xz, minimum_pitch, OCEAN_SWELL_ORBIT.y)
			&& ocean_orbit_unrestricted(bands.wind.displacement.xz, minimum_pitch, OCEAN_WIND_ORBIT.y)
			&& ocean_orbit_unrestricted(bands.detail.displacement.xz, minimum_pitch, OCEAN_DETAIL_ORBIT.y)) {
		travel = bands.swell.displacement.xz + bands.wind.displacement.xz + bands.detail.displacement.xz;
		mapping = bands.swell.mapping + (bands.wind.mapping - mat2(1.0)) + (bands.detail.mapping - mat2(1.0));
		hill_response = mat2(dot(normal_projection, vec3(1.0)));
		return;
	}
	OceanOrbitPitch pitch = ocean_surface_orbit_pitch(source, uniform_pitch);
	LimitedOceanOrbit swell = limit_ocean_orbit_band(bands.swell, pitch, open_water, OCEAN_SWELL_ORBIT);
	LimitedOceanOrbit wind = limit_ocean_orbit_band(bands.wind, pitch, open_water, OCEAN_WIND_ORBIT);
	LimitedOceanOrbit detail = limit_ocean_orbit_band(bands.detail, pitch, open_water, OCEAN_DETAIL_ORBIT);
	travel = swell.travel + wind.travel + detail.travel;
	mapping = mat2(1.0) + swell.deformation + wind.deformation + detail.deformation;
	// Different limiter responses can produce horizontal curvature even when the projected heights cancel.
	hill_response = normal_projection.x * swell.response + normal_projection.y * wind.response + normal_projection.z * detail.response;
}
