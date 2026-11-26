const float INNER_GRID_SCALE = 112.0;
const float SHELF_GRID_SCALE = 122.0;
const float HORIZON_GRID_SCALE = 8000.0;
const float HORIZON_STRETCH_POWER = 16.0;
uniform float swell_grid_half_intervals = 191.5;
uniform vec2 voyage_grid_center = vec2(0.0);

const int GRID_BRACKET_STEPS = 3;
const int GRID_NEWTON_STEPS = 3;

vec2 swell_grid_point(vec2 uv) {
	return uv * (INNER_GRID_SCALE + SHELF_GRID_SCALE * uv * uv + HORIZON_GRID_SCALE * pow(abs(uv), vec2(HORIZON_STRETCH_POWER)));
}

float swell_grid_span(float grid_radius) {
	return (INNER_GRID_SCALE + 3.0 * SHELF_GRID_SCALE * grid_radius * grid_radius
			+ (HORIZON_STRETCH_POWER + 1.0) * HORIZON_GRID_SCALE * pow(grid_radius, HORIZON_STRETCH_POWER)) / swell_grid_half_intervals;
}

float swell_grid_span_at(vec2 p) {
	p -= voyage_grid_center;
	float target = max(abs(p.x), abs(p.y));
	float lower = 0.0;
	float upper = min(1.0, target / INNER_GRID_SCALE);
	// Bracketing keeps Newton close to the correct branch on both sides of the shelf-to-horizon stretch.
	for (int i = 0; i < GRID_BRACKET_STEPS; i++) {
		float mid = (lower + upper) * 0.5;
		if (swell_grid_point(vec2(mid)).x < target) {
			lower = mid;
		} else {
			upper = mid;
		}
	}
	float u = (lower + upper) * 0.5;
	for (int i = 0; i < GRID_NEWTON_STEPS; i++) {
		float radius = swell_grid_point(vec2(u)).x;
		u -= (radius - target) / (swell_grid_half_intervals * swell_grid_span(u));
	}
	return swell_grid_span(u);
}
