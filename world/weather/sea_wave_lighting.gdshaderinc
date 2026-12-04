const vec2 SEA_WAVE_LIGHT_RANGE_M = vec2(48.0, 96.0);
const vec2 SEA_WAVE_SUN_RISE = vec2(0.01, 0.045);
const vec2 SEA_WAVE_SUN_SET = vec2(0.12, 0.31);
const float SEA_WAVE_NEAR_PROBE_M = 5.5;
const float SEA_WAVE_MAX_SUN_OCCLUSION = 0.80;
const float SEA_WAVE_MAX_SKY_OCCLUSION = 0.26;

float wave_light_probe(vec2 source, vec2 band_gains) {
	float blend = fft_snapshot_timing.x;
	float swell = band_gains.x * fft_interpolated_texel(fft_tile_uv(source, FFT_DOMAIN_M.x, 0.0), blend).y;
	float wind = band_gains.y * fft_interpolated_texel(fft_tile_uv(source, FFT_DOMAIN_M.y, FFT_TILE_ROWS), blend).y;
	return ocean_hill_sample(source).x + swell + wind;
}

float wave_sun_occlusion(vec2 source, float height_m, float wave_gain, float span, vec3 sun) {
	float low_sun = smoothstep(SEA_WAVE_SUN_RISE.x, SEA_WAVE_SUN_RISE.y, sun.y)
			* (1.0 - smoothstep(SEA_WAVE_SUN_SET.x, SEA_WAVE_SUN_SET.y, sun.y));
	if (low_sun <= 0.0 || !any(greaterThan(sea_scatter_irradiance.rgb, vec3(0.0)))) return 0.0;
	float horizontal = inversesqrt(dot(sun.xz, sun.xz));
	vec2 heading = sun.xz * horizontal;
	float rise = sun.y * horizontal;
	vec2 band_coverage = 1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, span * fft_peak_wavenumbers().xy);
	vec2 band_gains = fft_sea_gains * wave_gain * band_coverage;
	band_gains.x *= offshore_swell_transmission(source);
	float far_probe_m = clamp(0.24 * fft_swell_peak_m, 12.0, 28.0);
	float near_height = wave_light_probe(source + heading * SEA_WAVE_NEAR_PROBE_M, band_gains);
	float far_height = wave_light_probe(source + heading * far_probe_m, band_gains);
	float near_clearance = (near_height - height_m) / SEA_WAVE_NEAR_PROBE_M - rise;
	float far_clearance = (far_height - height_m) / far_probe_m - rise;
	// A small angular penumbra keeps the horizon transition continuous across sampled crests.
	return low_sun * SEA_WAVE_MAX_SUN_OCCLUSION * smoothstep(0.012, 0.11, max(near_clearance, far_clearance));
}

vec2 sea_wave_lighting(vec2 source, float wave_height_m, float wave_gain, float span, vec2 curvature, vec4 hill) {
	if (!voyage_open_water || hill_view_mode != 0 || special_sea_state.x != 0.0 || cross_sea_primary.w > 0.0
			|| cross_sea_secondary.w > 0.0 || hill_fft_frequency() != 1.0 || anomaly >= 1.0) return vec2(1.0);
	vec2 eye_delta = source - voyage_grid_center;
	vec2 range_sq = SEA_WAVE_LIGHT_RANGE_M * SEA_WAVE_LIGHT_RANGE_M;
	float coverage = (1.0 - anomaly) * (1.0 - smoothstep(range_sq.x, range_sq.y, dot(eye_delta, eye_delta)));
	if (coverage <= 0.0) return vec2(1.0);
	vec3 sun = mat3(coast_from_world) * sea_scatter_to_sun;
	float sun_shadow = wave_sun_occlusion(source, wave_height_m, wave_gain, span, sun);
	// Negative curvature distinguishes a sheltered bowl from a flat surface below mean water level.
	vec2 trough_slope = max(vec2(0.0), -curvature) / fft_peak_wavenumbers().xy;
	float bowl = smoothstep(0.035, 0.24, dot(trough_slope, vec2(1.0, 0.52)));
	float valley = smoothstep(0.5, 5.0, -hill.x) * (1.0 - smoothstep(0.10, 0.32, length(hill.yz)));
	float sky_shadow = SEA_WAVE_MAX_SKY_OCCLUSION * max(bowl, 0.55 * valley);
	return vec2(1.0) - coverage * vec2(sun_shadow, sky_shadow);
}
