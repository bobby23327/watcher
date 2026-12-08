uniform sampler2DArray sea_reflection_surface : repeat_disable, filter_nearest;
uniform sampler2DArray sea_reflection_heights : repeat_disable, filter_nearest;
uniform sampler2D sea_reflection_regions : repeat_disable, filter_nearest;
uniform int sea_reflection_region_count = 0;
uniform vec4 sea_reflection_atlas_bounds;
uniform float sea_reflection_max_height = 3.402823e38;
uniform float sea_reflection_cell_m = 1.0;

const float REFLECTION_AXIS_EPSILON = 0.00001;
const float REFLECTION_SAMPLE_SPACING_CELLS = 0.5;
const float REFLECTION_SURFACE_BIAS_M = 0.06;
const vec2 REFLECTION_PENUMBRA_SLOPE = vec2(0.015, 0.12);
const int REFLECTION_TILE_BITS = 3;
const int REFLECTION_TILE_MASK = (1 << REFLECTION_TILE_BITS) - 1;
const int REFLECTION_REGIONS_PER_GROUP = 4;
const float REFLECTION_ENVELOPE_GUARD_CELLS = 1.0;
const float REFLECTION_ENVELOPE_PRECISION_CELLS = 1048576.0;

struct SeaReflectionRay {
	vec2 origin_cells;
	vec2 heading;
	vec2 inverse_heading;
	float origin_y;
	float slope;
};

struct SeaReflectionGrid {
	ivec2 tiles;
	ivec2 last_cell;
	float tile_cells;
};

SeaReflectionGrid sea_reflection_grid() {
	ivec2 raster = textureSize(sea_reflection_surface, 0).xy;
	ivec2 tiles = textureSize(sea_reflection_heights, 0).xy;
	return SeaReflectionGrid(tiles, raster - ivec2(1), float(raster.x / tiles.x));
}

vec2 sea_reflection_interval(vec2 origin, vec2 inverse_heading, vec2 low, vec2 high) {
	vec2 a = (low - origin) * inverse_heading;
	vec2 b = (high - origin) * inverse_heading;
	vec2 enter = min(a, b);
	vec2 exit = max(a, b);
	return vec2(max(enter.x, enter.y), min(exit.x, exit.y));
}

float sea_reflection_tile_obstruction(SeaReflectionRay ray, vec2 interval, int layer, float peak,
		ivec2 last_cell, float obstruction, float penumbra) {
	int samples = int(ceil((interval.y - interval.x) / REFLECTION_SAMPLE_SPACING_CELLS));
	float height_budget = (peak - ray.origin_y) / sea_reflection_cell_m;
	float target_slope = obstruction + ray.slope;
	ivec2 previous_cell = ivec2(-1);
	for (int i = 0; i < samples; i++) {
		float distance_cells = mix(interval.x, interval.y, (float(i) + 0.5) / float(samples));
		if (height_budget <= target_slope * distance_cells) break;
		ivec2 cell = clamp(ivec2(ray.origin_cells + ray.heading * distance_cells), ivec2(0), last_cell);
		// A blocker in the same cell can only contribute a smaller slope at a greater distance.
		if (any(notEqual(cell, previous_cell))) {
			previous_cell = cell;
			float reach_m = distance_cells * sea_reflection_cell_m;
			float height = texelFetch(sea_reflection_surface, ivec3(cell, layer), 0).r;
			obstruction = max(obstruction, (height - ray.origin_y) / reach_m - ray.slope);
			if (obstruction >= penumbra) break;
			target_slope = obstruction + ray.slope;
		}
	}
	return obstruction;
}

vec2 sea_reflection_occupied_interval(SeaReflectionRay ray, int bounds, float tile_cells) {
	vec2 low = vec2(ivec2(bounds & REFLECTION_TILE_MASK, (bounds >> REFLECTION_TILE_BITS) & REFLECTION_TILE_MASK));
	vec2 high = vec2(ivec2((bounds >> (2 * REFLECTION_TILE_BITS)) & REFLECTION_TILE_MASK, bounds >> (3 * REFLECTION_TILE_BITS)));
	return sea_reflection_interval(ray.origin_cells, ray.inverse_heading, low * tile_cells, (high + 1.0) * tile_cells);
}

bool advance_reflection_tile(inout ivec2 tile, inout vec2 crossing, ivec2 tiles, vec2 axes, vec2 stride) {
	vec2 crossed = step(crossing, crossing.yx);
	tile += ivec2(axes * crossed);
	if (any(lessThan(tile, ivec2(0))) || any(greaterThanEqual(tile, tiles))) return false;
	crossing += crossed * stride;
	return true;
}

float sea_reflection_obstruction(SeaReflectionRay ray, SeaReflectionGrid grid, int layer,
		float peak_height, int bounds, float obstruction, float penumbra) {
	vec2 forward = step(vec2(0.0), ray.heading), axes = 2.0 * forward - 1.0;
	float tile_cells = grid.tile_cells;
	vec2 interval = sea_reflection_occupied_interval(ray, bounds, tile_cells);
	float start = max(REFLECTION_SAMPLE_SPACING_CELLS, interval.x);
	float target_slope = (ray.slope + obstruction) * sea_reflection_cell_m;
	if (start >= interval.y || peak_height <= ray.origin_y + start * target_slope) return obstruction;
	vec2 entry = ray.origin_cells + ray.heading * start;
	ivec2 tile = clamp(ivec2(floor(entry / tile_cells)), ivec2(0), grid.tiles - ivec2(1));
	vec2 next_crossing = ((vec2(tile) + forward) * tile_cells - ray.origin_cells) * ray.inverse_heading;
	vec2 stride = tile_cells * abs(ray.inverse_heading);
	for (int i = 0; i < grid.tiles.x + grid.tiles.y && start < interval.y; i++) {
		float ray_height = ray.origin_y + start * target_slope;
		if (peak_height <= ray_height) break;
		float end = min(interval.y, min(next_crossing.x, next_crossing.y));
		if (end > start) {
			float peak = texelFetch(sea_reflection_heights, ivec3(tile, layer), 0).r;
			if (peak > ray_height) {
				obstruction = sea_reflection_tile_obstruction(ray, vec2(start, end), layer, peak, grid.last_cell, obstruction, penumbra);
				if (obstruction >= penumbra) break;
				target_slope = (ray.slope + obstruction) * sea_reflection_cell_m;
			}
		}
		start = max(start, end);
		if (!advance_reflection_tile(tile, next_crossing, grid.tiles, axes, stride)) break;
	}
	return obstruction;
}

vec2 sea_reflection_world_interval(vec2 coast_xz, vec2 inverse_heading, vec4 bounds) {
	return sea_reflection_interval(coast_xz, inverse_heading, bounds.xy, bounds.zw);
}

bool sea_reflection_misses(vec2 interval) {
	return !(interval.y > max(0.0, interval.x));
}

float sea_reflection_guarded_start(float enter_m, bool precise_bounds) {
	// The world bounds are padded by the raster writer. Leave a further cell for the change to region-local coordinates.
	return precise_bounds ? max(REFLECTION_SAMPLE_SPACING_CELLS, enter_m / sea_reflection_cell_m - REFLECTION_ENVELOPE_GUARD_CELLS)
			: REFLECTION_SAMPLE_SPACING_CELLS;
}

bool sea_reflection_subcell_bounds(vec2 coast_xz) {
	vec4 coordinates = max(abs(coast_xz.xyxy), abs(sea_reflection_atlas_bounds));
	return all(lessThanEqual(coordinates, vec4(REFLECTION_ENVELOPE_PRECISION_CELLS * sea_reflection_cell_m)));
}

float sea_reflection_atlas_obstruction(vec3 origin, vec2 heading, vec2 inverse_heading, float slope,
		float atlas_start, bool precise_bounds, float penumbra) {
	int regions = sea_reflection_region_count;
	SeaReflectionGrid grid = sea_reflection_grid();
	float group_start = atlas_start;
	float obstruction = 0.0;
	float target_slope = slope * sea_reflection_cell_m;
	for (int layer = 0; layer < regions; layer++) {
		if (regions > REFLECTION_REGIONS_PER_GROUP && layer % REFLECTION_REGIONS_PER_GROUP == 0) {
			int group = regions + layer / REFLECTION_REGIONS_PER_GROUP;
			vec4 bounds = texelFetch(sea_reflection_regions, ivec2(group, 0), 0);
			vec2 group_span = sea_reflection_world_interval(origin.xz, inverse_heading, bounds);
			group_start = max(atlas_start, sea_reflection_guarded_start(group_span.x, precise_bounds));
			float group_peak = texelFetch(sea_reflection_regions, ivec2(group, 1), 0).r;
			if (sea_reflection_misses(group_span) || group_peak <= origin.y + group_start * target_slope) {
				layer += REFLECTION_REGIONS_PER_GROUP - 1;
				continue;
			}
		}
		vec4 region = texelFetch(sea_reflection_regions, ivec2(layer, 0), 0);
		if (region.z <= origin.y + group_start * target_slope) continue;
		vec2 origin_cells = (origin.xz - region.xy) / sea_reflection_cell_m;
		SeaReflectionRay ray = SeaReflectionRay(origin_cells, heading, inverse_heading, origin.y, slope);
		obstruction = sea_reflection_obstruction(ray, grid, layer, region.z, int(region.w), obstruction, penumbra);
		if (obstruction >= penumbra) break;
		target_slope = (slope + obstruction) * sea_reflection_cell_m;
	}
	return obstruction;
}

float sea_sky_geometry_visibility(vec3 coast_surface, vec3 world_ray, float roughness) {
	if (sea_reflection_region_count == 0) return 1.0;
	vec3 coast_ray = mat3(coast_from_world) * world_ray;
	float horizontal = length(coast_ray.xz);
	if (horizontal <= REFLECTION_AXIS_EPSILON) return 1.0;
	vec2 heading = coast_ray.xz / horizontal;
	vec2 inverse_heading = (2.0 * step(vec2(0.0), heading) - 1.0) / max(abs(heading), vec2(REFLECTION_AXIS_EPSILON));
	vec2 atlas_span = sea_reflection_world_interval(coast_surface.xz, inverse_heading, sea_reflection_atlas_bounds);
	if (sea_reflection_misses(atlas_span)) return 1.0;
	// The sky lookup uses the horizon for downward rays, so their occlusion is horizontal as well.
	float slope = max(coast_ray.y, 0.0) / horizontal;
	float raised_y = coast_surface.y + REFLECTION_SURFACE_BIAS_M;
	bool precise_bounds = sea_reflection_subcell_bounds(coast_surface.xz);
	float atlas_start = sea_reflection_guarded_start(atlas_span.x, precise_bounds);
	// Use the same guarded distance and arithmetic as the per-region rejection.
	if (sea_reflection_max_height <= raised_y + atlas_start * (slope * sea_reflection_cell_m)) return 1.0;
	float penumbra = mix(REFLECTION_PENUMBRA_SLOPE.x, REFLECTION_PENUMBRA_SLOPE.y, roughness * roughness);
	vec3 origin = vec3(coast_surface.x, raised_y, coast_surface.z);
	float obstruction = sea_reflection_atlas_obstruction(origin, heading, inverse_heading, slope, atlas_start, precise_bounds, penumbra);
	if (obstruction >= penumbra) return 0.0;
	return 1.0 - smoothstep(0.0, penumbra, obstruction);
}
