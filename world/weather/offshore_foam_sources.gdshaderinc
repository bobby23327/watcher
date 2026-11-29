#include "res://world/weather/offshore_foam_band_response.gdshaderinc"

float offshore_breaking_coverage(float depth_m) {
	return smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, depth_m / shoreline_extent);
}

vec4 offshore_parcel_births(vec2 source, vec4 compression, vec4 hill, mat2 mapping, vec2 gradient, float cell_m) {
	vec2 slope = parcel_crest_slope(hill, mapping, gradient);
	vec2 wind = normalize(ocean_wind);
	float back_slope = dot(slope, wind) / max(wave_scale, 0.001);
	float facing = 1.0 - smoothstep(TRAILING_SLOPE_RANGE.x, TRAILING_SLOPE_RANGE.y, back_slope);
	return offshore_band_births(compression / hill_foam_threshold(source), facing, cell_m) * hill_foam_gain(hill, wind);
}
