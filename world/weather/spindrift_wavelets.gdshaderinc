const uint WAVELET_TRIAL_STRIDE = 8u;
const uint WAVELET_GRID_SIDE = 15u;
const uint WAVELET_CELL_STEP = 89u;
const float WAVELET_CELL_M = 3.2;
const float WAVELET_REACH_M = 24.0;
const vec2 WAVELET_WIND_MPS = vec2(2.2, 5.0);
const vec2 WAVELET_CURVATURE_PER_M = vec2(0.21, 0.76);
const float WAVELET_MIN_CREST_M = 0.029;
const float WAVELET_CROSS_COMPRESSION = 0.019;
const float WAVELET_ONSET_LOOKBACK_S = 0.090;
const vec2 WAVELET_LIFETIME_S = vec2(0.29, 0.47);

struct WaveletSpectrum {
	vec2 source;
	vec2 gains;
	vec2 scaled_gains;
	vec3 coast;
	float frequency;
	vec3 chop_gain;
	vec3 ripple_gain;
};

vec2 wavelet_site(vec2 observer, uint trial) {
	// A traversal visits each world cell before testing that cell again.
	uint cell_id = (trial * WAVELET_CELL_STEP) % (WAVELET_GRID_SIDE * WAVELET_GRID_SIDE);
	vec2 offset = vec2(float(cell_id % WAVELET_GRID_SIDE), float(cell_id / WAVELET_GRID_SIDE));
	vec2 cell = floor(observer / WAVELET_CELL_M) + offset - float(WAVELET_GRID_SIDE / 2u);
	uint jitter = mix_bits(uint(int(cell.x)) ^ mix_bits(uint(int(cell.y))));
	return (cell + vec2(draw_random(jitter), draw_random(jitter))) * WAVELET_CELL_M;
}

WaveletSpectrum wavelet_spectrum(vec2 source, float span) {
	vec2 phase_step = span * fft_peak_wavenumbers().zw;
	vec2 gains = fft_band_gains().zw;
	float frequency = hill_fft_frequency();
	vec3 coast = frequency == 1.0 ? vec3(0.0) : hill_wave_control_mask(source);
	vec2 filtered = gains * (1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, phase_step));
	vec2 scaled = frequency == 1.0 ? filtered : gains * (1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, phase_step * frequency));
	mat3 wind_gains = (sea_surface_mask & SEA_SURFACE_PHYSICAL) != 0
			? sea_surface_wind_gains(sea_surface_waves(source)) : FFT_NOMINAL_WIND_GAINS;
	return WaveletSpectrum(source, filtered, scaled, coast, frequency, wind_gains[1], wind_gains[2]);
}

vec2 sample_wavelet_spectrum(WaveletSpectrum sea, float blend, bool derivatives, out mat2 mapping) {
	vec3 orbit = vec3(0.0);
	vec2 slope = vec2(0.0);
	mapping = mat2(1.0);
	vec2 curvature;
	vec3 axes = vec3(orbital_steepness, 1.0, orbital_steepness);
	accumulate_wind_cascade(sea.source, fft_detail_scale_m.x, 2.0 * FFT_TILE_ROWS, blend, axes,
			vec2(sea.gains.x, sea.scaled_gains.x), vec3(1.0, 0.0, 0.0), sea.frequency, sea.coast, sea.chop_gain, derivatives,
			orbit, slope, mapping, curvature.x);
	accumulate_wind_cascade(sea.source, fft_detail_scale_m.y, 3.0 * FFT_TILE_ROWS, blend, axes,
			vec2(sea.gains.y, sea.scaled_gains.y), vec3(1.0, 0.0, 0.0), sea.frequency, sea.coast, sea.ripple_gain, derivatives,
			orbit, slope, mapping, curvature.y);
	return vec2(orbit.y, dot(curvature, vec2(1.0, 0.38)));
}

float crossed_compression(mat2 mapping) {
	mat2 orbit = mapping - mat2(1.0);
	// The smaller eigenvalue of the symmetric compression tensor rejects a single ridge squeezing across its crest.
	return -0.5 * (orbit[0].x + orbit[1].y + length(vec2(orbit[0].x - orbit[1].y, orbit[0].y + orbit[1].x)));
}

float wavelet_impact(vec2 source, float span) {
	float interval = fft_snapshot_timing.y;
	WaveletSpectrum sea = wavelet_spectrum(source, span);
	float blend = fft_snapshot_timing.x;
	mat2 mapping;
	vec2 crest = sample_wavelet_spectrum(sea, blend, false, mapping);
	if (crest.x < WAVELET_MIN_CREST_M || crest.y < WAVELET_CURVATURE_PER_M.x) return 0.0;
	sample_wavelet_spectrum(sea, blend, true, mapping);
	float crossed = crossed_compression(mapping);
	if (crossed < WAVELET_CROSS_COMPRESSION) return 0.0;
	// Extend the current short interpolation segment by at most one snapshot to estimate the just-crossed threshold.
	sample_wavelet_spectrum(sea, blend - min(1.0, WAVELET_ONSET_LOOKBACK_S / interval), true, mapping);
	float earlier = crossed_compression(mapping);
	if (earlier >= WAVELET_CROSS_COMPRESSION) return 0.0;
	return mix(0.22, 0.99, smoothstep(WAVELET_CURVATURE_PER_M.x, WAVELET_CURVATURE_PER_M.y, crest.y))
			* mix(0.82, 1.0, smoothstep(0.01, 0.09, crossed - earlier));
}

bool find_wavelet(vec2 observer, uint number, inout uint seed, out SurfaceParcel parcel, out float strength) {
	if (number % WAVELET_TRIAL_STRIDE != 0u || draw_random(seed) >= sea_activity
			* smoothstep(WAVELET_WIND_MPS.x, WAVELET_WIND_MPS.y, length(air_velocity)) * (1.0 - smoothstep(0.45, 0.85, squall))) return false;
	vec2 site = wavelet_site(observer, number / WAVELET_TRIAL_STRIDE);
	vec2 offset = site - observer;
	float distance_m = length(offset);
	if (distance_m > WAVELET_REACH_M || dot(offset, observer_heading) < 0.34 * distance_m) return false;
	float span = swell_grid_span_at(site);
	strength = wavelet_impact(site, span);
	if (strength <= 0.0) return false;
	parcel = sample_parcel(site);
	return parcel.depth_m > OFFSHORE_WHITECAP_DEPTH_M.x && parcel.breaking < 0.35
			&& tide_pool_ocean_alpha(parcel.position.xz, parcel.position.y) > 0.5;
}

void release_wavelet(SurfaceParcel parcel, vec2 wind, float strength, float variation,
		out mat4 pose, out vec3 velocity, out vec4 state, out vec4 appearance) {
	mat4 world_from_coast = inverse(coast_from_world);
	vec2 axis = normalize(wind + vec2(wind.y, -wind.x) * (variation - 0.5) * 1.8);
	pose = mat4(1.0);
	pose[0].xyz = mat3(world_from_coast) * vec3(axis.y, 0.0, -axis.x);
	pose[1].xyz = world_from_coast[1].xyz;
	pose[2].xyz = mat3(world_from_coast) * vec3(axis.x, 0.0, axis.y);
	pose[3].xyz = (world_from_coast * vec4(parcel.position, 1.0)).xyz;
	velocity = mat3(world_from_coast) * vec3(wind.x, 0.0, wind.y) * mix(0.20, 0.56, strength);
	state = vec4(parcel.source, 0.0, WAVELET_SPLASH_SIZE_OFFSET + strength);
	appearance = vec4(variation, mix(WAVELET_LIFETIME_S.x, WAVELET_LIFETIME_S.y, strength), parcel.span, 1.0);
}
