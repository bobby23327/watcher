uniform float swell_grid_half_intervals = 191.5;
uniform float swell_grid_cell_m = 0.22;
uniform vec2 voyage_grid_center = vec2(0.0);

const float SWELL_GRID_EXTENT_M = 8234.0;
const float SWELL_GRID_CORE_END = 0.25;
const float SWELL_GRID_SHELF_START = 0.65;
const float SWELL_GRID_HORIZON_START = 0.76;
const float SWELL_GRID_SHELF_SLOPE = 240.0;

// The CPU uses this same C1 mapping to locate the triangles under the camera and the hull.
vec4 swell_grid_profile() {
	float inner = swell_grid_cell_m * swell_grid_half_intervals;
	float ramp = SWELL_GRID_SHELF_START - SWELL_GRID_CORE_END;
	float acceleration = (SWELL_GRID_SHELF_SLOPE - inner) / ramp;
	float shelf = inner * SWELL_GRID_CORE_END + 0.5 * (inner + SWELL_GRID_SHELF_SLOPE) * ramp;
	float horizon = shelf + SWELL_GRID_SHELF_SLOPE * (SWELL_GRID_HORIZON_START - SWELL_GRID_SHELF_START);
	return vec4(inner, acceleration, shelf, horizon);
}

float swell_horizon_curve(float horizon) {
	float width = 1.0 - SWELL_GRID_HORIZON_START;
	return (1.0 - sqrt(SWELL_GRID_SHELF_SLOPE * width / (SWELL_GRID_EXTENT_M - horizon))) / width;
}

float swell_grid_radius(float u, vec4 profile) {
	if (u <= SWELL_GRID_CORE_END) return profile.x * u;
	if (u < SWELL_GRID_SHELF_START) {
		float v = u - SWELL_GRID_CORE_END;
		return profile.x * SWELL_GRID_CORE_END + v * (profile.x + 0.5 * profile.y * v);
	}
	if (u <= SWELL_GRID_HORIZON_START) return profile.z + SWELL_GRID_SHELF_SLOPE * (u - SWELL_GRID_SHELF_START);
	if (u >= 1.0) return SWELL_GRID_EXTENT_M;
	float tail = u - SWELL_GRID_HORIZON_START;
	float scale = 1.0 - swell_horizon_curve(profile.w) * tail;
	return profile.w + SWELL_GRID_SHELF_SLOPE * tail / (scale * scale);
}

vec2 swell_grid_point(vec2 uv) {
	vec4 profile = swell_grid_profile();
	return sign(uv) * vec2(swell_grid_radius(abs(uv.x), profile), swell_grid_radius(abs(uv.y), profile));
}

float swell_grid_span(float u) {
	if (u <= SWELL_GRID_CORE_END) return swell_grid_cell_m;
	vec4 profile = swell_grid_profile();
	if (u < SWELL_GRID_SHELF_START)
		return (profile.x + profile.y * (u - SWELL_GRID_CORE_END)) / swell_grid_half_intervals;
	if (u <= SWELL_GRID_HORIZON_START) return SWELL_GRID_SHELF_SLOPE / swell_grid_half_intervals;
	float v = swell_horizon_curve(profile.w) * (min(u, 1.0) - SWELL_GRID_HORIZON_START);
	float scale = 1.0 - v;
	return SWELL_GRID_SHELF_SLOPE * (1.0 + v) / (scale * scale * scale * swell_grid_half_intervals);
}

float swell_grid_span_at(vec2 p) {
	vec2 relative = abs(p - voyage_grid_center);
	float r = max(relative.x, relative.y);
	vec4 profile = swell_grid_profile();
	float core = profile.x * SWELL_GRID_CORE_END;
	if (r <= core) return swell_grid_cell_m;
	if (r < profile.z) return sqrt(profile.x * profile.x + 2.0 * profile.y * (r - core)) / swell_grid_half_intervals;
	if (r <= profile.w) return SWELL_GRID_SHELF_SLOPE / swell_grid_half_intervals;
	float tail = (min(r, SWELL_GRID_EXTENT_M) - profile.w) / SWELL_GRID_SHELF_SLOPE;
	float root = sqrt(1.0 + 4.0 * swell_horizon_curve(profile.w) * tail);
	return 0.25 * SWELL_GRID_SHELF_SLOPE * root * (1.0 + root) * (1.0 + root) / swell_grid_half_intervals;
}
