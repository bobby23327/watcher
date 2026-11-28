#include "res://world/weather/shore_impact/coast_impact.gdshaderinc"
#include "res://world/weather/coast_frame.gdshaderinc"

const float WATER_EDGE_DEPTH_M = 0.08;
const vec2 SWASH_LIP_DEPTH_M = vec2(0.05, 0.40);
const float BEACH_BREAKER_LIMIT_M = 0.65;
const vec2 ROLLER_CENTER_DEPTH_M = vec2(0.105, 0.28);
const vec2 ROLLER_HALF_WIDTH_M = vec2(0.092, 0.16);
const float ROLLER_SCALLOP_DEPTH_M = 0.19;
const float ROLLER_FOLD_SCALE = 0.13;
const float MIN_IMPACT_CORE_FRACTION = 0.50;
const float EDGE_NOISE_M = 0.027;
const float DRAINAGE_RELIEF_M = 0.065;
const float DRAINAGE_FADE_DEPTH_M = 0.22;
const float DRAINING_SHEET_FRACTION = 0.52;
const float CONTACT_SHADOW_DEPTH_M = 0.042;
const vec2 SWASH_VIEW_RANGE_M = vec2(48.0, 80.0);
const vec2 SHELF_ROCK_FRACTION = vec2(0.2, 0.75);
const vec2 SWASH_FACE_SLOPE_RANGE = vec2(-0.11, 0.13);
const vec2 ROLLER_UV_PER_M = vec2(0.46, 0.25);
const float ROLLER_FINE_SCALE = 1.93;
const vec2 RECEDING_FOAM_COVER = vec2(0.14, 0.75);
const float LIP_RELIEF_HEIGHT_M = 0.040;
const float LIP_LIGHT_STEP_M = 0.030;
const vec2 BACKWASH_FILTER_RANGE_M = vec2(0.012, 0.095);
const vec2 STRANDED_FILTER_RANGE_M = vec2(0.002, 0.019);
const vec2 STRANDED_WALL_UV_PER_M = vec2(0.75, 1.45);
const float STRANDED_CROSS_SCALE = 1.83;
const float STRANDED_SUBPIXEL_STEP = 0.16;
const float STRANDED_RESOLVED_FOOTPRINT_FRACTION = 0.42;
const vec2 STRANDED_FAR_FADE_M = vec2(0.16, 0.32);
const float STRANDED_LACE_MAX_COVER = 0.30;
const vec3 STRANDED_LACE_PIGMENT = vec3(0.54, 0.60, 0.61);
const vec2 AFTERWASH_EXPOSURE_M = vec2(0.08, 0.38);

struct SwashEdge {
	float opacity;
	float contact_shadow;
	float core;
	float sun_occlusion;
};

float swash_noise(vec2 p, float clock, float footprint_m) {
	vec2 uv = p * 0.84 + vec2(0.031, -0.047) * clock;
	float lod = log2(max(1.0, footprint_m * 0.84 * float(textureSize(breakup, 0).x)));
	return textureLod(breakup, uv, lod).r - 0.5;
}

float surveyed_sand(float rock_fraction) {
	return 1.0 - smoothstep(SHELF_ROCK_FRACTION.x, SHELF_ROCK_FRACTION.y, rock_fraction);
}

float shoreline_column(float scene_column, float local_hit, float survey_column, float rock_fraction) {
	float lip_limit = BEACH_BREAKER_LIMIT_M + EDGE_NOISE_M;
	if (survey_column >= lip_limit || local_hit >= 1.0) return scene_column;
	// A grazing ray can see sky or a distant cliff beyond the wet sand immediately below the wave.
	float fallback = surveyed_sand(rock_fraction) * (1.0 - local_hit);
	if (fallback <= 0.0) return scene_column;
	return mix(min(scene_column, lip_limit), survey_column, fallback);
}

float sand_drainage(vec2 p) {
	// Shallow rivulets recur in the same depressions as successive sheets recede.
	float bend = sin(dot(p, vec2(0.87, -0.56))) + 0.55 * sin(dot(p, vec2(1.42, 0.68)));
	float channel = sin(dot(p, vec2(3.8, 1.3)) + 1.6 * bend);
	return smoothstep(-0.70, 0.85, channel + 0.38 * sin(dot(p, vec2(-2.1, 5.4)) + bend));
}

float draining_sand_water(vec2 p, float retained, float pixel_m) {
	const vec2 RIDGE_DRAIN_LEVEL = vec2(0.10, 0.83);
	const vec2 RIDGE_FILTER_M = vec2(0.15, 0.55);
	float filtered = smoothstep(RIDGE_FILTER_M.x, RIDGE_FILTER_M.y, pixel_m);
	float mean = smoothstep(RIDGE_DRAIN_LEVEL.x, RIDGE_DRAIN_LEVEL.y, retained);
	float channels = mean;
	if (filtered < 1.0) {
		// The same ridges that split the incoming sheet emerge first as the bed drains.
		float ridge = mix(RIDGE_DRAIN_LEVEL.x, RIDGE_DRAIN_LEVEL.y, sand_drainage(p));
		channels = mix(smoothstep(ridge - 0.08, ridge + 0.10, retained), mean, filtered);
	}
	return retained * mix(0.08, 0.94, channels);
}

float rippled_column(float column, float fleck, float raised_sand) {
	float relief = EDGE_NOISE_M * fleck * smoothstep(0.0, 0.02, column);
	float sheet = max(0.0, column + relief);
	float drained = min(DRAINAGE_RELIEF_M, DRAINING_SHEET_FRACTION * sheet) * raised_sand;
	return sheet - drained * (1.0 - smoothstep(WATER_EDGE_DEPTH_M, DRAINAGE_FADE_DEPTH_M, column));
}

float underside_shore_opacity(vec2 p, vec2 sounding, float height, float range_m, float footprint_m) {
	float column = height + sounding.x;
	if (column >= DRAINAGE_FADE_DEPTH_M) return 1.0;
	float detail = 1.0 - smoothstep(SWASH_VIEW_RANGE_M.x, SWASH_VIEW_RANGE_M.y, range_m);
	float fleck = detail > 0.0 ? swash_noise(p, wave_clock, footprint_m) * detail : 0.0;
	float depth = rippled_column(column, fleck, detail * sand_drainage(p));
	return mix(1.0, smoothstep(0.0, WATER_EDGE_DEPTH_M, depth), surveyed_sand(sounding.y));
}

struct SwashFlow {
	vec2 orbit;
	float advance;
	float sand;
	float runup;
};

float swash_wall(vec2 uv, float texels_per_m, float footprint_m) {
	float lod = log2(max(1.0, texels_per_m * footprint_m * float(textureSize(wind_sea_detail, 0).x)));
	return textureLod(wind_sea_detail, uv, lod).b;
}

struct RollerRelief {
	vec2 uv;
	float height;
};

float roller_band(float depth, float advance, float fold, float bubbles, float threads) {
	float center = mix(ROLLER_CENTER_DEPTH_M.x, ROLLER_CENTER_DEPTH_M.y, advance) + ROLLER_SCALLOP_DEPTH_M * fold;
	float width = mix(ROLLER_HALF_WIDTH_M.x, ROLLER_HALF_WIDTH_M.y, advance);
	float rim = 1.0 - smoothstep(0.30 * width, width, abs(depth - center));
	// A spilling lip traps air across the front. The sheet behind it drains first through the open cells.
	float sheet = 1.0 - smoothstep(center, center + width, depth);
	float wake = smoothstep(center - width, center, depth) * (1.0 - smoothstep(center, BEACH_BREAKER_LIMIT_M, depth));
	float clumps = smoothstep(0.18, 0.80, bubbles + 0.25 * threads);
	float crest = rim * mix(0.16 + 0.22 * advance, 1.0, clumps);
	float lace = mix(RECEDING_FOAM_COVER.x, RECEDING_FOAM_COVER.y, threads);
	float wash = sheet * bubbles * mix(lace, 0.78, advance);
	float cover = max(crest * mix(lace, 1.0, advance), max(wash, wake * threads));
	return smoothstep(0.0, WATER_EDGE_DEPTH_M, depth) * cover;
}

float beach_roller(vec2 p, float depth, SwashFlow flow, float fleck, float footprint_m, out RollerRelief relief) {
	vec2 parcel = p - 0.52 * flow.orbit;
	vec2 sideways = vec2(-shore_wave_heading.y, shore_wave_heading.x);
	vec2 axes = vec2(dot(parcel, shore_wave_heading), dot(parcel, sideways));
	vec2 travel = vec2(wave_clock * 0.18 + flow.advance * 0.31, wave_clock * 0.047);
	float fold = swash_noise(parcel * ROLLER_FOLD_SCALE, wave_clock * 0.66, footprint_m * ROLLER_FOLD_SCALE);
	vec2 uv = (axes - travel) * ROLLER_UV_PER_M + vec2(fold, fleck) * 0.20;
	float wall = swash_wall(uv, ROLLER_UV_PER_M.x, footprint_m);
	vec2 cross_uv = uv.yx * ROLLER_FINE_SCALE + vec2(0.41, 0.12 * fold - 0.07 * flow.advance);
	float fine = swash_wall(cross_uv, ROLLER_UV_PER_M.x * ROLLER_FINE_SCALE, footprint_m);
	relief = RollerRelief(cross_uv, fine);
	float bubbles = smoothstep(-0.28, 0.16, fold + 0.58 * fleck + 0.22 * fine);
	float threads = smoothstep(0.17, 0.62, wall * (0.72 + 0.28 * fine) + 0.28 * fold);
	return roller_band(depth, flow.advance, fold, bubbles, threads);
}

#ifdef AERATED_FOAM_LIGHT
float lip_sun_occlusion(RollerRelief relief, vec2 p, float fleck, float footprint_m, bool beach) {
	if (sea_scatter_to_sun.y <= 0.0) return 0.0;
	vec2 offset_m = LIP_LIGHT_STEP_M * coastal_horizontal_direction(sea_scatter_to_sun);
	float rise;
	if (beach) {
		vec2 sideways = vec2(-shore_wave_heading.y, shore_wave_heading.x);
		vec2 offset_uv = vec2(dot(offset_m, shore_wave_heading), dot(offset_m, sideways)) * ROLLER_UV_PER_M;
		float lit = swash_wall(relief.uv + offset_uv.yx * ROLLER_FINE_SCALE, ROLLER_UV_PER_M.x * ROLLER_FINE_SCALE, footprint_m);
		rise = lit - relief.height;
	} else {
		rise = swash_noise(p + offset_m, wave_clock, footprint_m) - fleck;
	}
	// A ridge blocks only the part that rises above the light ray between the two samples.
	float excess_m = rise * LIP_RELIEF_HEIGHT_M - LIP_LIGHT_STEP_M * sea_scatter_to_sun.y;
	return smoothstep(0.0, LIP_RELIEF_HEIGHT_M * 0.58, excess_m);
}
#endif

float swash_strike(vec2 p, float depth, bool near_lip, float footprint_m, inout float fleck) {
	if (!has_coast_footprint(p)) return 0.0;
	if (!near_lip) fleck = swash_noise(p, wave_clock, footprint_m);
	float lip = smoothstep(SWASH_LIP_DEPTH_M.x, 0.09, depth) * (1.0 - smoothstep(0.27, SWASH_LIP_DEPTH_M.y, depth));
	return filtered_coast_foam(p, wave_clock, fleck, lip, false);
}

SwashEdge water_swash(vec2 p, float water_column, float surveyed_column, float footprint_m, float range_m, SwashFlow flow) {
	SwashEdge edge = SwashEdge(1.0, 0.0, 0.0, 0.0);
	float near_weight = 1.0 - smoothstep(SWASH_VIEW_RANGE_M.x, SWASH_VIEW_RANGE_M.y, range_m);
	if (near_weight <= 0.0) return SwashEdge(smoothstep(0.0, WATER_EDGE_DEPTH_M, water_column), 0.0, 0.0, 0.0);
	bool near_lip = water_column < BEACH_BREAKER_LIMIT_M + EDGE_NOISE_M;
	float fleck = near_lip ? swash_noise(p, wave_clock, footprint_m) : 0.0;
	float ridges = near_lip && flow.sand > 0.0 ? sand_drainage(p) * flow.sand * near_weight : 0.0;
	float depth = rippled_column(water_column, fleck * near_weight, ridges);
	float strike = swash_strike(p, depth, near_lip, footprint_m, fleck);
	if (!near_lip && strike <= 0.0) return edge;
	edge.opacity = smoothstep(0.0, WATER_EDGE_DEPTH_M, depth);
	edge.contact_shadow = near_weight * smoothstep(0.004, 0.014, depth) * (1.0 - smoothstep(0.014, CONTACT_SHADOW_DEPTH_M, depth));
	// The wet-side roller follows the continuous wave even between sparse impact cells.
	float beach = flow.sand * (1.0 - smoothstep(0.48, 0.85, surveyed_column));
	RollerRelief relief = RollerRelief(vec2(0.0), 0.0);
	float roller = 0.0;
	if (near_lip && beach > 0.0 && depth > 0.0)
		roller = beach * mix(0.49, 1.0, flow.runup) * beach_roller(p, depth, flow, fleck, footprint_m, relief);
	// Even the troughs between clumps carry whitewater across an active rebound.
	strike *= mix(MIN_IMPACT_CORE_FRACTION, 1.0, smoothstep(-0.36, 0.09, fleck));
	edge.core = near_weight * max(roller, strike);
	#ifdef AERATED_FOAM_LIGHT
		if (edge.core > 0.0)
			edge.sun_occlusion = lip_sun_occlusion(relief, p, fleck, footprint_m, roller >= strike);
	#endif
	return edge;
}

float exposed_afterwash(float column) {
	return smoothstep(-AFTERWASH_EXPOSURE_M.y, -AFTERWASH_EXPOSURE_M.x, column)
			* (1.0 - smoothstep(-0.015, 0.055, column));
}

float draining_shore_film(vec2 walls, float turbulence, float density, float dilution, float filter_width, float pixel_m) {
	// Small partitions drain before the coarser Voronoi rims. At low concentration only the strongest rims connect.
	float rim = max(walls.x * mix(0.88, 1.0, turbulence), walls.y * mix(0.64, 0.84, turbulence));
	float threshold = mix(1.20, -0.18, sqrt(clamp(density, 0.0, 1.0))) + 0.12 * dilution;
	float width = clamp(filter_width, 0.045, 0.16);
	float resolved = smoothstep(threshold - width, threshold + width, rim);
	float unresolved = smoothstep(BACKWASH_FILTER_RANGE_M.x, BACKWASH_FILTER_RANGE_M.y, pixel_m);
	float mean_coverage = 0.32 * clamp(1.0 - threshold, 0.0, 1.0) + 0.68 * (1.0 - smoothstep(-0.15, 0.48, threshold));
	return mix(resolved, mean_coverage, unresolved);
}

float stranded_wall_height(vec2 uv, vec2 cross_offset, float filter_m) {
	float main = swash_wall(uv, STRANDED_WALL_UV_PER_M.y, filter_m);
	float fine = swash_wall(uv.yx * STRANDED_CROSS_SCALE + cross_offset, STRANDED_WALL_UV_PER_M.y * STRANDED_CROSS_SCALE, filter_m);
	return main * (0.65 + 0.35 * fine);
}

float stranded_thread_coverage(vec2 uv, vec2 cross_offset, float threshold, float pixel_m) {
	// Mipmapping heights before thresholding erases sparse threads. Preserve their measured footprint coverage.
	float area = 0.65 * max(1.025 - threshold, 0.0);
	if (pixel_m >= STRANDED_FILTER_RANGE_M.y) return area;
	float unresolved = smoothstep(STRANDED_FILTER_RANGE_M.x, STRANDED_FILTER_RANGE_M.y, pixel_m);
	float width = mix(0.075, 0.15, unresolved);
	float footprint = pixel_m * STRANDED_RESOLVED_FOOTPRINT_FRACTION;
	if (pixel_m <= STRANDED_FILTER_RANGE_M.x)
		return smoothstep(threshold - width, threshold + width, stranded_wall_height(uv, cross_offset, footprint));
	// Two symmetric subpixel samples integrate the surviving wall through a camera pan.
	vec2 spread = STRANDED_WALL_UV_PER_M * (STRANDED_SUBPIXEL_STEP * pixel_m);
	float left = stranded_wall_height(uv - spread, cross_offset, footprint);
	float right = stranded_wall_height(uv + spread, cross_offset, footprint);
	vec2 sides = smoothstep(vec2(threshold - width), vec2(threshold + width), vec2(left, right));
	return mix(0.5 * (sides.x + sides.y), area, unresolved);
}

vec2 backwash_direction(vec3 world_normal) {
	vec2 slope = coastal_horizontal_direction(world_normal);
	return length(slope) > 0.01 ? normalize(slope) : shore_wave_heading;
}

float stranded_lace(vec2 p, float retained, float column, float pixel_m, vec2 seaward) {
	float exposed = exposed_afterwash(column);
	if (retained <= 0.008 || exposed <= 0.0) return 0.0;
	float pull = smoothstep(0.0, AFTERWASH_EXPOSURE_M.y, -column);
	vec2 axes = vec2(dot(p, seaward), dot(p, vec2(-seaward.y, seaward.x)));
	// Draining grains move only centimetres; a broken strand should still be recognizable on the next frame.
	float clump = swash_noise(p * 0.67, wave_clock * 0.30, pixel_m * 0.67);
	vec2 drift = vec2(0.13 * pull + wave_clock * 0.022, 0.032 * clump);
	vec2 uv = (axes - drift) * STRANDED_WALL_UV_PER_M + vec2(clump * 0.22);
	float threshold = mix(1.10, 0.70, sqrt(retained));
	float remnants = stranded_thread_coverage(uv, vec2(0.31, 0.13 * pull), threshold - 0.18 * clump, pixel_m);
	remnants *= 1.0 - smoothstep(STRANDED_FAR_FADE_M.x, STRANDED_FAR_FADE_M.y, pixel_m);
	return exposed * STRANDED_LACE_MAX_COVER * remnants;
}
