uniform vec4 fft_band_contributions = vec4(1.0);

const float MAX_DETAIL_SLOPE_GAIN = 1.7;
const vec2 OFFSHORE_OPTICS_DEPTH_M = vec2(10.0, 24.0);
const vec4 FFT_SLOPE_FREQUENCY_SCALE = vec4(1.5, 2.0, 1.0, 1.0);

vec2 offshore_fft_slope(vec2 parcel, float domain_m, float tile_row, float blend) {
	vec2 uv = fft_tile_uv(parcel, domain_m, tile_row);
	return fft_interpolated_texel(uv + fft_layer_step(), blend).ga;
}

vec3 offshore_fft_face(vec2 parcel, float pixel_span, float column_m, float view_range) {
	if (column_m <= OFFSHORE_OPTICS_DEPTH_M.x || all(lessThanEqual(offshore_slope_amplitudes * fft_band_contributions, vec4(0.0)))) return vec3(0.0);
	vec4 amplitude = offshore_slope_amplitudes * smoothstep(OFFSHORE_OPTICS_DEPTH_M.x, OFFSHORE_OPTICS_DEPTH_M.y, column_m);
	if (sea_wind_speed_mps > 0.0 && fft_sea_gains.y > 0.0 && any(greaterThan(fft_band_contributions.zw, vec2(0.0)))
			&& fft_has_detail_bands(textureSize(fft_sea_field, 0)))
		amplitude *= sea_optical_band_weights(parcel, pixel_span, view_range);
	// Restore mesh-filtered slopes only while the pixel footprint can resolve them.
	vec4 slope_wavenumber = fft_peak_wavenumbers() * FFT_SLOPE_FREQUENCY_SCALE;
	vec4 resolved = 1.0 - smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, pixel_span * slope_wavenumber);
	// The atlas already contains the authored amplitude; only use the contribution as an on/off mask for texture reads.
	vec4 weight = amplitude * resolved * sign(fft_band_contributions);
	float t = fft_snapshot_blend(wave_clock);
	vec2 slope = vec2(0.0);
	if (weight.x > 0.0) slope += weight.x * offshore_fft_slope(parcel, FFT_DOMAIN_M.x, 0.0, t);
	if (weight.y > 0.0) slope += weight.y * offshore_fft_slope(parcel, FFT_DOMAIN_M.y, FFT_TILE_ROWS, t);
	if (weight.z > 0.0) slope += weight.z * offshore_fft_slope(parcel, fft_detail_scale_m.x, 2.0 * FFT_TILE_ROWS, t);
	if (weight.w > 0.0) slope += weight.w * offshore_fft_slope(parcel, fft_detail_scale_m.y, 3.0 * FFT_TILE_ROWS, t);
	vec4 rms_slope = amplitude * fft_band_contributions * slope_wavenumber;
	float variance = dot(rms_slope * rms_slope, 1.0 - resolved * resolved);
	mat2 to_world = mat2(inverse_surface_map.xy, inverse_surface_map.zw);
	vec2 mapped_slope = to_world * slope;
	mapped_slope *= min(1.0, MAX_DETAIL_SLOPE_GAIN * length(slope) / max(length(mapped_slope), 0.0001));
	return vec3(mapped_slope, variance);
}

float residual_wind_train_gain(float column_m) {
	vec2 gain = fft_band_gains().zw;
	float deep = smoothstep(OFFSHORE_OPTICS_DEPTH_M.x, OFFSHORE_OPTICS_DEPTH_M.y, column_m);
	// Only retire the old metre-scale normal trains where the shared geometry or its optical slopes supply their power.
	vec2 delivered = max(vec2(0.0), gain - offshore_slope_amplitudes.zw * (1.0 - deep));
	vec2 rms_slope = delivered * fft_band_contributions.zw * (TAU / fft_detail_scale_m.zw);
	return sqrt(max(0.0, 1.0 - dot(rms_slope, rms_slope) / WIND_TRAIN_SLOPE_POWER));
}
