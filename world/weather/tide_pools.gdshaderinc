#ifndef TIDE_POOLS
#define TIDE_POOLS
uniform vec4 u_CoastBounds = vec4(0.0);
uniform sampler2D u_TidalTerrain : hint_default_black, repeat_disable, filter_linear;
uniform sampler2D u_BarrierMap : hint_default_black, repeat_disable, filter_nearest;
uniform sampler2D u_PoolStateMap : hint_default_black, repeat_disable, filter_linear;
uniform float u_TideLevel = 0.0;
uniform float u_WaveEnvelope = 0.0;
uniform int u_TidePoolDebugMode = 0;

const int TIDE_DEBUG_OFF = 0;
const int TIDE_DEBUG_BARRIER = 1;
const int TIDE_DEBUG_PITS = 2;
const int TIDE_DEBUG_CUTOUT = 3;
const int TIDE_DEBUG_STATE = 4;
const float PIT_WAVE_RECOVERY_M = 0.35;
const vec2 PIT_SURFACE_FADE_M = vec2(-0.08, 0.02);
const vec2 RETAINED_FILM_DEPTH_M = vec2(0.001, 0.005);
const float RETAINED_BANK_FEATHER_M = 0.03;
const float MIN_OCEAN_COVER = 0.005;
const int BARRIER_PRESENCE_CHANNEL = 1;

bool tide_pool_in_survey(vec2 coast_xz) {
	vec2 offset = coast_xz - u_CoastBounds.xy;
	return all(greaterThanEqual(offset, vec2(0.0))) && all(lessThan(offset, u_CoastBounds.zw));
}

ivec2 tide_pool_cell(vec2 coast_xz, ivec2 size) {
	// Explicit addressing keeps exact cell boundaries consistent with the CPU across graphics drivers.
	ivec2 cell = ivec2((coast_xz - u_CoastBounds.xy) * (vec2(size) / u_CoastBounds.zw));
	return min(cell, size - ivec2(1));
}

float tide_pool_bed_height(vec2 coast_xz) {
	return textureLod(u_TidalTerrain, (coast_xz - u_CoastBounds.xy) / u_CoastBounds.zw, 0.0).r;
}

vec2 tide_pool_barrier(vec2 coast_xz) {
	if (!tide_pool_in_survey(coast_xz)) return vec2(0.0);
	return texelFetch(u_BarrierMap, tide_pool_cell(coast_xz, textureSize(u_BarrierMap, 0)), 0).rg;
}

vec2 tide_pool_state(vec2 coast_xz) {
	if (!tide_pool_in_survey(coast_xz)) return vec2(0.0);
	return texelFetch(u_PoolStateMap, tide_pool_cell(coast_xz, textureSize(u_PoolStateMap, 0)), 0).rg;
}

float tide_pool_bank_support(vec2 corner, vec2 owning_cell, vec2 cell_m) {
	vec2 toward = sign(corner) * cell_m;
	vec2 weight = abs(corner);
	float across_x = float(tide_pool_barrier(owning_cell + vec2(toward.x, 0.0)).g > 0.0);
	float across_z = float(tide_pool_barrier(owning_cell + vec2(0.0, toward.y)).g > 0.0);
	float diagonal = float(tide_pool_barrier(owning_cell + toward).g > 0.0);
	// Feather inside the bank so an isolated cell cannot spill onto a neighbouring ridge.
	return mix(mix(1.0, across_x, weight.x), mix(across_z, diagonal, weight.x), weight.y);
}

float tide_pool_bed_cover(float support, float pixel_width, float depth_over_bed) {
	float edge = smoothstep(0.5, 0.76 + min(pixel_width, 0.15), support);
	return edge * smoothstep(0.0, RETAINED_BANK_FEATHER_M, depth_over_bed);
}

float tide_pool_sand_wetness(vec2 p, vec2 capillary_m) {
	if (!tide_pool_in_survey(p)) return 0.0;
	vec2 dimensions = vec2(textureSize(u_PoolStateMap, 0));
	vec2 grid = (p + capillary_m - u_CoastBounds.xy) * (dimensions / u_CoastBounds.zw);
	vec2 center = floor(grid) + 0.5;
	vec2 f = grid - center;
	// A quadratic spline gives drying sand a continuous gradient through the cell centres and corners.
	vec2 left = 0.5 * (0.5 - f) * (0.5 - f);
	vec2 right = 0.5 * (0.5 + f) * (0.5 + f);
	vec2 a = (center - left / (1.0 - right)) / dimensions;
	vec2 b = (center + 1.0) / dimensions;
	float row_a = mix(textureLod(u_PoolStateMap, a, 0.0).g, textureLod(u_PoolStateMap, vec2(b.x, a.y), 0.0).g, right.x);
	float row_b = mix(textureLod(u_PoolStateMap, vec2(a.x, b.y), 0.0).g, textureLod(u_PoolStateMap, b, 0.0).g, right.x);
	return mix(row_a, row_b, right.y);
}

float tide_pool_cell_cover(vec2 barrier, float surface_y) {
	if (barrier.g <= 0.0) return 1.0;
	float open = smoothstep(0.0, PIT_SURFACE_FADE_M.y, u_WaveEnvelope - barrier.r);
	// Bright foam should enter gently over the first millimetres of overtopping.
	return open * open * smoothstep(PIT_SURFACE_FADE_M.x, PIT_SURFACE_FADE_M.y, surface_y - barrier.r);
}

float tide_pool_neighbour_cover(ivec2 cell, ivec2 last, float gap_cells, float surface_y) {
	vec2 barrier = texelFetch(u_BarrierMap, clamp(cell, ivec2(0), last), 0).rg;
	const float RIM_FEATHER_CELLS = 0.5;
	return mix(tide_pool_cell_cover(barrier, surface_y), 1.0, smoothstep(0.0, RIM_FEATHER_CELLS, gap_cells));
}

float tide_pool_ocean_alpha(vec2 p, float surface_y) {
	if (!tide_pool_in_survey(p)) return 1.0;
	ivec2 size = textureSize(u_BarrierMap, 0);
	vec2 grid = (p - u_CoastBounds.xy) * (vec2(size) / u_CoastBounds.zw);
	ivec2 last = size - ivec2(1);
	ivec2 cell = min(ivec2(grid), last);
	vec2 offset = grid - (vec2(cell) + 0.5);
	ivec2 toward = ivec2(sign(offset));
	// The gather footprint encloses every cell that can feather into this fragment.
	vec2 corner = vec2(cell + min(toward, ivec2(0)) + ivec2(1)) / vec2(size);
	vec4 barriers = textureGather(u_BarrierMap, corner, BARRIER_PRESENCE_CHANNEL);
	if (all(lessThanEqual(barriers, vec4(0.0)))) return 1.0;
	vec2 gap = max(vec2(0.0), 0.5 - abs(offset));
	float cover = tide_pool_cell_cover(texelFetch(u_BarrierMap, cell, 0).rg, surface_y);
	// Feather out onto the bank. Interpolating sill heights here would let waves leak into an isolated cell.
	cover = min(cover, tide_pool_neighbour_cover(cell + ivec2(toward.x, 0), last, gap.x, surface_y));
	cover = min(cover, tide_pool_neighbour_cover(cell + ivec2(0, toward.y), last, gap.y, surface_y));
	return min(cover, tide_pool_neighbour_cover(cell + toward, last, length(gap), surface_y));
}
#endif
