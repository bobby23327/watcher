uniform sampler2D fft_sea_field : hint_default_black, repeat_enable, filter_linear;
uniform vec2 fft_sea_times = vec2(0.0, 1.0);
uniform vec2 fft_sea_gains = vec2(0.0);

const float FFT_GRID_SIDE = 64.0;
const float FFT_LAYER_ROWS = FFT_GRID_SIDE + 1.0;
const float FFT_TILE_ROWS = 3.0 * FFT_LAYER_ROWS;
const float FFT_ATLAS_ROWS = 4.0 * FFT_TILE_ROWS;
const vec2 FFT_DOMAIN_M = vec2(384.0, 80.0);
const float FFT_SHORT_PEAK_M = 10.0;
uniform float fft_swell_peak_m = 76.8;
const vec2 FFT_LOD_PHASE_STEP = vec2(1.2, 2.8);

vec3 fft_interpolated_field(vec2 uv, float blend) {
	vec3 earlier = textureLod(fft_sea_field, uv, 0.0).rgb;
	vec3 later = textureLod(fft_sea_field, uv + vec2(0.0, 0.5), 0.0).rgb;
	return mix(earlier, later, blend);
}

void accumulate_fft_cascade(vec2 source, float domain_m, float tile_row, float blend, vec3 amplitude,
		inout vec3 displacement, inout vec2 gradient, inout mat2 mapping) {
	vec2 grid = fract(source / domain_m) * FFT_GRID_SIDE;
	vec2 uv = (grid + vec2(0.5, 0.5 + tile_row)) / vec2(FFT_GRID_SIDE, FFT_ATLAS_ROWS);
	vec2 layer = vec2(0.0, FFT_LAYER_ROWS / FFT_ATLAS_ROWS);
	displacement += fft_interpolated_field(uv, blend) * amplitude;
	// Filtering nodal derivatives keeps compression continuous as a breaking front crosses FFT cells.
	vec3 dx = fft_interpolated_field(uv + layer, blend) * amplitude;
	vec3 dz = fft_interpolated_field(uv + 2.0 * layer, blend) * amplitude;
	gradient += vec2(dx.y, dz.y);
	mapping[0] += dx.xz;
	mapping[1] += dz.xz;
}

void sample_fft_orbits(vec2 source, float span, float clock, float choppiness,
		out vec3 displacement, out vec2 gradient, out mat2 mapping) {
	displacement = vec3(0.0);
	gradient = vec2(0.0);
	mapping = mat2(vec2(1.0, 0.0), vec2(0.0, 1.0));
	float duration = fft_sea_times.y - fft_sea_times.x;
	float t = duration > 0.0 ? clamp((clock - fft_sea_times.x) / duration, 0.0, 1.0) : 0.0;
	vec2 peak_wavenumber = TAU / vec2(fft_swell_peak_m, FFT_SHORT_PEAK_M);
	vec2 gains = fft_sea_gains * (1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, span * peak_wavenumber));
	vec3 axes = vec3(choppiness, 1.0, choppiness);
	if (gains.x > 0.0) {
		accumulate_fft_cascade(source, FFT_DOMAIN_M.x, 0.0, t, axes * gains.x, displacement, gradient, mapping);
	}
	if (gains.y > 0.0) {
		accumulate_fft_cascade(source, FFT_DOMAIN_M.y, FFT_TILE_ROWS, t, axes * gains.y, displacement, gradient, mapping);
	}
}
