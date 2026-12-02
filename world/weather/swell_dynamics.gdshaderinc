uniform float swell_grid_half_intervals = 191.5;
uniform float swell_grid_removed_intervals = 0.0;
uniform float swell_grid_cell_m = 0.22;
uniform bool swell_grid_hill_rings = false;
uniform vec2 voyage_grid_center = vec2(0.0);

const float SWELL_GRID_EXTENT_M = 8234.0;
const float SWELL_GRID_PRESERVED_RINGS = 54.5;
const float SWELL_VOYAGE_HALF_INTERVALS = 127.5;
const float SWELL_HILL_RAMP_INTERVALS = 16.0;
const float SWELL_HILL_HORIZON_INTERVALS = 9.0;
const float SWELL_HILL_CELL_M = 22.0;
const float SWELL_GRID_CORE_RATIO = 0.25;
const float SWELL_GRID_AXIS_ANCHOR_END_SCALE = 2.0;
const float SWELL_GRID_ANCHOR_BLEND_START_CELLS = 16.0;
const float SWELL_GRID_ANCHOR_BLEND_END_CELLS = 34.0;

struct SwellGridProfile {
	vec4 ends; // Ring indices at the end of the core, near ramp, hill ramp and constant spacing.
	vec4 radii;
	vec4 steps; // Shelf and offshore spacing, followed by the two ramp growth rates.
};

float swell_reference_half_intervals() {
	return swell_grid_half_intervals + swell_grid_removed_intervals;
}

float swell_ring_expansion() {
	if (swell_grid_removed_intervals == 0.0) return 0.0;
	float tail = swell_grid_half_intervals - SWELL_GRID_PRESERVED_RINGS;
	return swell_grid_removed_intervals / (tail * tail);
}

// Keep radius, inverse and derivative in the same ring coordinates as OceanSurfaceGrid.
SwellGridProfile swell_grid_profile() {
	float near_intervals = swell_grid_hill_rings ? SWELL_VOYAGE_HALF_INTERVALS : swell_reference_half_intervals();
	float shelf = 0.65 * near_intervals;
	float ramp = swell_grid_hill_rings ? SWELL_HILL_RAMP_INTERVALS : 0.0;
	float horizon = swell_grid_hill_rings ? swell_reference_half_intervals() - SWELL_HILL_HORIZON_INTERVALS : 0.76 * near_intervals;
	SwellGridProfile grid;
	grid.ends = vec4(SWELL_GRID_CORE_RATIO * near_intervals, shelf, shelf + ramp, horizon);
	float shelf_step = 240.0 / near_intervals;
	float hill_step = swell_grid_hill_rings ? SWELL_HILL_CELL_M : shelf_step;
	grid.steps = vec4(shelf_step, hill_step, (shelf_step - swell_grid_cell_m) / (shelf - grid.ends.x),
			log(hill_step / shelf_step) / SWELL_HILL_RAMP_INTERVALS);
	grid.radii.x = grid.ends.x * swell_grid_cell_m;
	grid.radii.y = grid.radii.x + 0.5 * (swell_grid_cell_m + shelf_step) * (shelf - grid.ends.x);
	grid.radii.z = grid.radii.y + (swell_grid_hill_rings ? (hill_step - shelf_step) / grid.steps.w : 0.0);
	grid.radii.w = grid.radii.z + hill_step * (horizon - grid.ends.z);
	return grid;
}

float swell_horizon_curve(SwellGridProfile grid) {
	float width = swell_reference_half_intervals() - grid.ends.w;
	return (1.0 - sqrt(grid.steps.y * width / (SWELL_GRID_EXTENT_M - grid.radii.w))) / width;
}

float swell_grid_ramp(float ring, float step_m, float growth) {
	return ring * (step_m + 0.5 * growth * ring);
}

float swell_grid_radius(float ring, SwellGridProfile grid) {
	if (ring >= swell_reference_half_intervals()) return SWELL_GRID_EXTENT_M;
	if (ring <= grid.ends.x) return swell_grid_cell_m * ring;
	if (ring < grid.ends.y) return grid.radii.x + swell_grid_ramp(ring - grid.ends.x, swell_grid_cell_m, grid.steps.z);
	if (ring < grid.ends.z) return grid.radii.y + grid.steps.x * (exp(grid.steps.w * (ring - grid.ends.y)) - 1.0) / grid.steps.w;
	if (ring <= grid.ends.w) return grid.radii.z + grid.steps.y * (ring - grid.ends.z);
	float tail = ring - grid.ends.w, scale = 1.0 - swell_horizon_curve(grid) * tail;
	return grid.radii.w + grid.steps.y * tail / (scale * scale);
}

vec2 swell_grid_point(vec2 uv, SwellGridProfile grid) {
	vec2 ring = abs(uv) * swell_grid_half_intervals;
	vec2 outside = max(vec2(0.0), ring - SWELL_GRID_PRESERVED_RINGS);
	ring += swell_ring_expansion() * outside * outside;
	return sign(uv) * vec2(swell_grid_radius(ring.x, grid), swell_grid_radius(ring.y, grid));
}

vec2 swell_grid_point(vec2 uv) {
	return swell_grid_point(uv, swell_grid_profile());
}

vec2 swell_grid_source(vec2 uv) {
	SwellGridProfile grid = swell_grid_profile();
	vec2 ring = uv * swell_grid_half_intervals;
	vec2 anchor = floor(voyage_grid_center / swell_grid_cell_m + 0.5);
	if (max(abs(ring.x), abs(ring.y)) <= grid.ends.x)
		return (anchor + floor(ring) + 0.5) * swell_grid_cell_m;
	vec2 local = swell_grid_point(uv, grid);
	float radius = max(abs(local.x), abs(local.y));
	float blend_end = grid.radii.x + SWELL_GRID_ANCHOR_BLEND_END_CELLS * swell_grid_cell_m;
	if (radius >= blend_end) return voyage_grid_center + local;
	vec2 offset = anchor * swell_grid_cell_m - voyage_grid_center;
	float blend_start = grid.radii.x + SWELL_GRID_ANCHOR_BLEND_START_CELLS * swell_grid_cell_m;
	float cross_weight = 1.0 - smoothstep(blend_start, blend_end, radius);
	vec2 axis_weight = 1.0 - smoothstep(grid.radii.x, SWELL_GRID_AXIS_ANCHOR_END_SCALE * grid.radii.x, abs(local));
	return voyage_grid_center + local + offset * axis_weight * cross_weight;
}

float swell_reference_span(float ring, SwellGridProfile grid) {
	if (ring <= grid.ends.x) return swell_grid_cell_m;
	if (ring < grid.ends.y) return swell_grid_cell_m + grid.steps.z * (ring - grid.ends.x);
	if (ring < grid.ends.z) return grid.steps.x * exp(grid.steps.w * (ring - grid.ends.y));
	if (ring <= grid.ends.w) return grid.steps.y;
	float v = swell_horizon_curve(grid) * (ring - grid.ends.w), scale = 1.0 - v;
	return grid.steps.y * (1.0 + v) / (scale * scale * scale);
}

float swell_grid_span(float u) {
	float ring = min(u, 1.0) * swell_grid_half_intervals;
	float outside = max(0.0, ring - SWELL_GRID_PRESERVED_RINGS);
	float expansion = swell_ring_expansion();
	return (1.0 + 2.0 * expansion * outside) * swell_reference_span(ring + expansion * outside * outside, swell_grid_profile());
}

vec2 swell_ramp_pitch(float distance_m, float step_m, float growth) {
	float pitch = sqrt(step_m * step_m + 2.0 * growth * distance_m);
	return vec2(pitch, growth / pitch);
}

vec2 swell_grid_pitch_at_radius(float r, SwellGridProfile grid) {
	if (r <= grid.radii.x) return vec2(swell_grid_cell_m, 0.0);
	if (r < grid.radii.y) return swell_ramp_pitch(r - grid.radii.x, swell_grid_cell_m, grid.steps.z);
	if (r < grid.radii.z) return vec2(grid.steps.x + grid.steps.w * (r - grid.radii.y), grid.steps.w);
	if (r <= grid.radii.w) return vec2(grid.steps.y, 0.0);
	float tail = (min(r, SWELL_GRID_EXTENT_M) - grid.radii.w) / grid.steps.y;
	float curve = swell_horizon_curve(grid);
	float root = sqrt(1.0 + 4.0 * curve * tail);
	float pitch = 0.25 * grid.steps.y * root * (1.0 + root) * (1.0 + root);
	float growth = r < SWELL_GRID_EXTENT_M ? 0.5 * curve * (1.0 + root) * (1.0 + 3.0 * root) / root : 0.0;
	return vec2(pitch, growth);
}

float swell_reference_ring_at_radius(float r, SwellGridProfile grid, float pitch) {
	if (r <= grid.radii.x) return r / swell_grid_cell_m;
	if (r < grid.radii.y) return grid.ends.x + 2.0 * (r - grid.radii.x) / (swell_grid_cell_m + pitch);
	if (r < grid.radii.z) return grid.ends.y + log(pitch / grid.steps.x) / grid.steps.w;
	if (r <= grid.radii.w) return grid.ends.z + (r - grid.radii.z) / grid.steps.y;
	if (r >= SWELL_GRID_EXTENT_M) return swell_reference_half_intervals();
	float t = (r - grid.radii.w) / grid.steps.y;
	float root = 1.0 + sqrt(1.0 + 4.0 * swell_horizon_curve(grid) * t);
	return grid.ends.w + 4.0 * t / (root * root);
}

float swell_grid_span_at(vec2 p) {
	vec2 relative = abs(p - voyage_grid_center);
	float r = max(relative.x, relative.y);
	SwellGridProfile grid = swell_grid_profile();
	float pitch = swell_grid_pitch_at_radius(r, grid).x;
	float expansion = swell_ring_expansion();
	if (expansion == 0.0 || r <= swell_grid_radius(SWELL_GRID_PRESERVED_RINGS, grid)) return pitch;
	float outside = swell_reference_ring_at_radius(r, grid, pitch) - SWELL_GRID_PRESERVED_RINGS;
	return pitch * sqrt(1.0 + 4.0 * expansion * outside);
}
