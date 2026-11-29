// Both the Godot surface shaders and the shore impact compute shader sample this atlas.
const float FFT_GRID_SIDE = 64.0;
const float FFT_LAYER_ROWS = FFT_GRID_SIDE + 1.0;
const float FFT_TILE_ROWS = 3.0 * FFT_LAYER_ROWS;
const int FFT_BANDS_PER_FRAME = 4;
const vec2 FFT_DETAIL_GAIN_RATIO = vec2(0.24, 0.08);

bool fft_has_detail_bands(ivec2 size) {
	return size.y == 2 * FFT_BANDS_PER_FRAME * int(FFT_TILE_ROWS);
}

vec2 fft_atlas_uv(vec2 source, float domain_m, float row, vec2 size) {
	return (fract(source / domain_m) * size.x + vec2(0.5, row + 0.5)) / size;
}

vec3 fft_short_gains(float wind, vec2 detail_rms) {
	return vec3(wind, detail_rms.x >= 0.0 ? detail_rms.x : wind * FFT_DETAIL_GAIN_RATIO.x,
			detail_rms.y >= 0.0 ? detail_rms.y : wind * FFT_DETAIL_GAIN_RATIO.y);
}

vec3 fft_wind_snapshot(sampler2D atlas, vec2 source, vec3 wind_domains_m, vec3 gains, int frame) {
	ivec2 size = textureSize(atlas, 0);
	float row = 0.5 * float(size.y * frame) + FFT_TILE_ROWS;
	vec3 wind = gains.x * textureLod(atlas, fft_atlas_uv(source, wind_domains_m.x, row, vec2(size)), 0.0).rgb;
	if (fft_has_detail_bands(size)) {
		vec2 chop_uv = fft_atlas_uv(source, wind_domains_m.y, row + FFT_TILE_ROWS, vec2(size));
		vec2 ripple_uv = fft_atlas_uv(source, wind_domains_m.z, row + 2.0 * FFT_TILE_ROWS, vec2(size));
		wind += gains.y * textureLod(atlas, chop_uv, 0.0).rgb;
		wind += gains.z * textureLod(atlas, ripple_uv, 0.0).rgb;
	}
	return wind;
}
