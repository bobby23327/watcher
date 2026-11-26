shader_type spatial;
render_mode cull_disabled, ambient_light_disabled, fog_disabled;
#include "res://world/weather/sea_scattering.gdshaderinc"
#define AERATED_FOAM_LIGHT
#include "res://world/weather/sea_cloud_light.gdshaderinc"
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap;
uniform float wave_clock = 1.7;
#include "res://world/weather/shore_impact/coastal_swash.gdshaderinc"
#include "res://world/weather/tide_pools.gdshaderinc"

uniform bool relief_enabled = true;
uniform bool measure_threads = false;
uniform bool measure_wet_sand = false;
uniform bool measure_coast_frame = false;
uniform vec3 slope_world = vec3(0.8, 0.0, 0.6);
uniform float footprint_m = 0.018;
uniform vec2 camera_shift_m = vec2(0.0);
const int REFERENCE_AXIS_SAMPLES = 6;
const float DRAINING_FILM = 0.62;
const float EXPOSED_SAND_M = -0.105;

float sand_coverage(vec2 p, float footprint) {
	return stranded_lace(p, DRAINING_FILM, EXPOSED_SAND_M, footprint, backwash_direction(slope_world));
}

float reference_coverage(vec2 p) {
	float total = 0.0;
	for (int i = 0; i < REFERENCE_AXIS_SAMPLES; i++) {
		for (int j = 0; j < REFERENCE_AXIS_SAMPLES; j++) {
			vec2 offset = (vec2(float(i), float(j)) + 0.5) / float(REFERENCE_AXIS_SAMPLES) - 0.5;
			total += sand_coverage(p + footprint_m * offset, 0.0001);
		}
	}
	return total / float(REFERENCE_AXIS_SAMPLES * REFERENCE_AXIS_SAMPLES);
}

SwashEdge sample_shore(vec2 uv) {
	vec2 p = (uv - 0.5) * 2.4;
	float depth = mix(0.02, 0.30, uv.y);
	return water_swash(p, depth, depth, 0.005, 3.0, SwashFlow(vec2(0.13, -0.08), 0.78, 1.0, 1.0));
}

void fragment() {
	ALBEDO = AERATED_CORE_ALBEDO;
	ROUGHNESS = 1.0;
	SPECULAR = 0.0;
	sea_sun_visibility = 1.0;
	if (measure_wet_sand) {
		const float PROFILE_STEP_M = 0.01;
		vec2 p = vec2(FRAGCOORD.x * PROFILE_STEP_M, 0.5);
		float wet = tide_pool_sand_wetness(p, vec2(0.0));
		ALBEDO = vec3(0.0);
		EMISSION = vec3(float(wet > 0.10 && wet < 0.90), wet, tide_pool_state(p).g);
		sea_foam_light = vec2(0.0);
	} else if (measure_coast_frame) {
		SwashEdge edge = sample_shore(UV);
		ALBEDO = vec3(0.0);
		EMISSION = vec3(edge.sun_occlusion, sand_coverage((UV - 0.5) * 2.4, 0.008) / STRANDED_LACE_MAX_COVER, 0.0);
		sea_foam_light = vec2(0.0);
	} else if (measure_threads) {
		vec2 p = FRAGCOORD.xy * footprint_m + camera_shift_m;
		float point = sand_coverage(p, 0.0001);
		float filtered = sand_coverage(p, footprint_m);
		ALBEDO = vec3(0.0);
		EMISSION = vec3(point, filtered, reference_coverage(p)) / STRANDED_LACE_MAX_COVER;
		sea_foam_light = vec2(0.0);
	} else {
		SwashEdge edge = sample_shore(UV);
		sea_foam_light = vec2(edge.core, relief_enabled ? edge.sun_occlusion : 0.0);
		ALBEDO *= edge.core;
		EMISSION = ALBEDO * vec3(0.13, 0.15, 0.18);
	}
}
