#include "res://world/weather/shore_impact/coast_impact.gdshaderinc"

const float WATER_EDGE_DEPTH_M = 0.08;
const vec2 SWASH_LIP_DEPTH_M = vec2(0.05, 0.40);
const float EDGE_NOISE_M = 0.027;
const float CONTACT_SHADOW_DEPTH_M = 0.042;
const vec2 SWASH_VIEW_RANGE_M = vec2(48.0, 80.0);
const vec2 SHELF_ROCK_FRACTION = vec2(0.2, 0.75);
const vec2 SWASH_FACE_SLOPE_RANGE = vec2(-0.19, 0.23);
const float STRANDED_LACE_MAX_COVER = 0.19;
const vec3 STRANDED_LACE_PIGMENT = vec3(0.40, 0.46, 0.47);
const vec2 AFTERWASH_EXPOSURE_M = vec2(0.08, 0.38);

struct SwashEdge {
	float opacity;
	float contact_shadow;
	float core;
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
	float lip_limit = SWASH_LIP_DEPTH_M.y + EDGE_NOISE_M;
	if (survey_column >= lip_limit || local_hit >= 1.0) return scene_column;
	// A grazing ray can see sky or a distant cliff beyond the wet sand immediately below the wave.
	float fallback = surveyed_sand(rock_fraction) * (1.0 - local_hit);
	if (fallback <= 0.0) return scene_column;
	return mix(min(scene_column, lip_limit), survey_column, fallback);
}

float rippled_column(float column, float fleck) {
	return max(0.0, column + EDGE_NOISE_M * fleck * smoothstep(0.0, 0.02, column));
}

float underside_shore_opacity(vec2 p, vec2 sounding, float height, float range_m, float footprint_m) {
	float column = height + sounding.x;
	if (column >= WATER_EDGE_DEPTH_M + EDGE_NOISE_M) return 1.0;
	float detail = 1.0 - smoothstep(SWASH_VIEW_RANGE_M.x, SWASH_VIEW_RANGE_M.y, range_m);
	float fleck = detail > 0.0 ? swash_noise(p, wave_clock, footprint_m) * detail : 0.0;
	return mix(1.0, smoothstep(0.0, WATER_EDGE_DEPTH_M, rippled_column(column, fleck)), surveyed_sand(sounding.y));
}

struct SwashFlow {
	vec2 orbit;
	float advance;
	float sand;
};

float swash_wall(vec2 uv, float texels_per_m, float footprint_m) {
	float lod = log2(max(1.0, texels_per_m * footprint_m * float(textureSize(wind_sea_detail, 0).x)));
	return textureLod(wind_sea_detail, uv, lod).b;
}

float beach_roller(vec2 p, float depth, SwashFlow flow, float fleck, float footprint_m) {
	vec2 parcel = p - 0.52 * flow.orbit;
	vec2 sideways = vec2(-shore_wave_heading.y, shore_wave_heading.x);
	vec2 axes = vec2(dot(parcel, shore_wave_heading), dot(parcel, sideways));
	vec2 travel = vec2(wave_clock * 0.18 + flow.advance * 0.31, wave_clock * 0.047);
	float fold = swash_noise(parcel * 0.32, wave_clock * 0.66, footprint_m * 0.32);
	vec2 uv = (axes - travel) * vec2(0.65, 0.43) + vec2(fold, fleck) * 0.20;
	float wall = swash_wall(uv, 0.65, footprint_m);
	vec2 cross_uv = uv.yx * 1.93 + vec2(0.41, 0.12 * fold - 0.07 * flow.advance);
	float fine = swash_wall(cross_uv, 1.26, footprint_m);
	float front_m = mix(0.12, 0.21, flow.advance) + 0.17 * fold + 0.072 * fleck;
	float crest = smoothstep(0.015, 0.075, depth) * (1.0 - smoothstep(front_m - 0.035, front_m + 0.065, depth));
	float fringe = smoothstep(0.055, 0.12, depth) * (1.0 - smoothstep(front_m, SWASH_LIP_DEPTH_M.y, depth));
	float bubbles = smoothstep(-0.28, 0.16, fold + 0.58 * fleck + 0.22 * fine);
	float threads = smoothstep(0.26, 0.77, wall * (0.67 + 0.33 * fine) + 0.30 * fold);
	return clamp(crest * (0.28 + 0.70 * bubbles) + fringe * threads * (0.34 + 0.49 * bubbles), 0.0, 1.0);
}

SwashEdge water_swash(vec2 p, float water_column, float surveyed_column, float footprint_m, float range_m, SwashFlow flow) {
	SwashEdge edge = SwashEdge(1.0, 0.0, 0.0);
	float near_weight = 1.0 - smoothstep(SWASH_VIEW_RANGE_M.x, SWASH_VIEW_RANGE_M.y, range_m);
	if (near_weight <= 0.0) return SwashEdge(smoothstep(0.0, WATER_EDGE_DEPTH_M, water_column), 0.0, 0.0);
	if (water_column > SWASH_LIP_DEPTH_M.y + EDGE_NOISE_M && surveyed_column > 6.0) return edge;
	bool near_lip = water_column < SWASH_LIP_DEPTH_M.y + EDGE_NOISE_M;
	float fleck = near_lip ? swash_noise(p, wave_clock, footprint_m) : 0.0;
	float depth = rippled_column(water_column, fleck * near_weight);
	edge.opacity = smoothstep(0.0, WATER_EDGE_DEPTH_M, depth);
	edge.contact_shadow = near_weight * smoothstep(0.004, 0.014, depth) * (1.0 - smoothstep(0.014, CONTACT_SHADOW_DEPTH_M, depth));
	// The wet-side roller follows the continuous wave even between sparse impact cells.
	float beach = flow.sand * (1.0 - smoothstep(0.48, 0.85, surveyed_column));
	if (near_lip && beach > 0.0 && depth > 0.0)
		edge.core = beach * beach_roller(p, depth, flow, fleck, footprint_m);
	CoastContact hit = coast_impact(p, wave_clock);
	float strike = 0.0;
	if (hit.isolated_rock) {
		if (!near_lip) fleck = swash_noise(p, wave_clock, footprint_m);
		strike = islet_breaker(hit, shore_wave_heading, 0.35 * fleck);
	} else if (near_lip && hit.energy > 0.0) {
		float lip = smoothstep(SWASH_LIP_DEPTH_M.x, 0.09, depth) * (1.0 - smoothstep(0.27, SWASH_LIP_DEPTH_M.y, depth));
		strike = lip * beach_front(hit, 0.32 * fleck) * smoothstep(0.0, 0.38, hit.age);
	}
	edge.core = near_weight * max(edge.core, strike * smoothstep(-0.36, 0.09, fleck));
	return edge;
}

float exposed_afterwash(float column) {
	return smoothstep(-AFTERWASH_EXPOSURE_M.y, -AFTERWASH_EXPOSURE_M.x, column)
			* (1.0 - smoothstep(-0.015, 0.055, column));
}

float stranded_lace(vec2 p, float retained, float column, float pixel_m, vec2 seaward) {
	float exposed = exposed_afterwash(column);
	if (retained <= 0.008 || exposed <= 0.0) return 0.0;
	float pull = smoothstep(0.0, AFTERWASH_EXPOSURE_M.y, -column);
	vec2 axes = vec2(dot(p, seaward), dot(p, vec2(-seaward.y, seaward.x)));
	// Draining grains move only centimetres; a broken strand should still be recognizable on the next frame.
	float clump = swash_noise(p * 0.67, wave_clock * 0.30, pixel_m * 0.67);
	vec2 drift = vec2(0.13 * pull + wave_clock * 0.022, 0.032 * clump);
	vec2 uv = (axes - drift) * vec2(0.75, 1.45) + vec2(clump * 0.22);
	float thread = swash_wall(uv, 1.45, pixel_m);
	float grain = swash_wall(uv.yx * 1.83 + vec2(0.31, 0.13 * pull), 2.65, pixel_m);
	float threshold = mix(1.10, 0.70, sqrt(retained));
	float remnants = smoothstep(threshold - 0.075, threshold + 0.075, thread * (0.65 + 0.35 * grain) + 0.18 * clump);
	return exposed * STRANDED_LACE_MAX_COVER * remnants;
}
