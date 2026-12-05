uniform vec4 fft_band_contributions = vec4(1.0);
uniform vec3 fft_wind_slope_covariance = vec3(1.0, 0.0, 1.0);
uniform vec3 fft_chop_slope_covariance = vec3(1.0, 0.0, 1.0);

const float MAX_DETAIL_SLOPE_GAIN = 1.7;
const vec2 OFFSHORE_OPTICS_DEPTH_M = vec2(10.0, 24.0);
const vec4 FFT_SLOPE_FREQUENCY_SCALE = vec4(1.5, 2.0, 1.0, 1.0);
const float FFT_OPTICAL_HALF_GAIN_RADIANS = 2.0;
const float FFT_OPTICAL_MIN_GAIN = 1.0 / 256.0;
const vec2 CROSS_RIPPLE_TILE_M = vec2(3.4, 2.25);
const vec2 CROSS_RIPPLE_TRAVEL_MPS = vec2(0.53, 0.39);
const float CROSS_RIPPLE_SLOPE_GAIN = 1.40;
const float MAX_CROSS_RIPPLE_GAIN = 0.22;

float optical_wind_frequency() {
#ifdef OCEAN_HILL_COUPLING
	return hill_fft_frequency();
#else
	return 1.0;
#endif
}

vec2 offshore_fft_slope(vec2 parcel, float domain_m, float tile_row, float blend) {
	vec2 uv = fft_tile_uv(parcel, domain_m, tile_row);
	return fft_interpolated_texel(uv + fft_layer_step(), blend).ga;
}

vec3 crossing_ripple_grain(vec2 parcel, mat2 gradient, vec2 bearing, vec2 origin, float period_m, float travel_m) {
	mat2 frame = wind_frame(bearing);
	vec2 uv = (transpose(frame) * parcel - vec2(travel_m, 0.0)) / period_m + origin;
	mat2 grad = transpose(frame) * gradient * (1.0 / period_m);
	vec3 grain = filtered_wind_slopes(textureGrad(wind_sea_detail, uv, grad[0], grad[1]), 1.0);
	return vec3(frame * grain.xy, grain.z);
}

vec3 calm_short_ripple_face(vec2 parcel, mat2 gradient, vec2 short_slope, float clock, float column_m) {
	// Feed the sub-metre normals only from the incoming swell energy left in the finest FFT band.
	float total = max(0.0, fft_detail_rms_m.y);
	float wind = fft_sea_gains.y * FFT_DETAIL_GAIN_RATIO.y;
	// Subtract a tenth of a millimetre of RMS in quadrature so float rounding of pure wind never wakes these samples.
	const float ROUNDING_ENERGY_M2 = 0.00000001;
	float energy = (total - wind) * (total + wind) - ROUNDING_ENERGY_M2;
	if (energy <= 0.0 || fft_band_contributions.w <= 0.0 || column_m <= 0.25
			|| !fft_has_detail_bands(textureSize(fft_sea_field, 0))) return vec3(0.0);
	float steepness = sqrt(energy) * fft_band_contributions.w * TAU / fft_detail_scale_m.w;
	float exposure = smoothstep(0.25, 2.5, column_m) * mix(0.76, 1.16, smoothstep(0.02, 0.22, length(short_slope)));
	float gain = min(MAX_CROSS_RIPPLE_GAIN, CROSS_RIPPLE_SLOPE_GAIN * steepness) * exposure;
	vec2 travel = CROSS_RIPPLE_TRAVEL_MPS * clock;
	vec3 first = crossing_ripple_grain(parcel, gradient, vec2(0.8, 0.6), vec2(0.14, 0.38), CROSS_RIPPLE_TILE_M.x, travel.x);
	vec3 second = crossing_ripple_grain(parcel, gradient, vec2(-0.6, 0.8), vec2(0.67, 0.19), CROSS_RIPPLE_TILE_M.y, travel.y);
	vec2 slope = 0.80 * first.xy + 0.60 * second.xy;
	vec2 mapped = mat2(inverse_surface_map.xy, inverse_surface_map.zw) * slope;
	mapped *= min(1.0, MAX_DETAIL_SLOPE_GAIN * length(slope) / max(length(mapped), 0.0001));
	return vec3(gain * mapped, gain * gain * (0.64 * first.z + 0.36 * second.z));
}

struct OffshoreFftFootprint {
	float longest_m;
	vec4 squared_m;
};

float directional_span_squared(mat2 footprint, vec3 covariance) {
	vec2 x = vec2(footprint[0].x, footprint[1].x);
	vec2 z = vec2(footprint[0].y, footprint[1].y);
	vec2 power = covariance.x * x * x + 2.0 * covariance.y * x * z + covariance.z * z * z;
	return max(power.x, power.y);
}

OffshoreFftFootprint offshore_fft_footprint(mat2 gradient, float longest_m) {
	// Keep the isotropic filter on the long swell and the shortest ripples.
	float square = longest_m * longest_m;
	return OffshoreFftFootprint(longest_m, vec4(square, directional_span_squared(gradient, fft_wind_slope_covariance),
			directional_span_squared(gradient, fft_chop_slope_covariance), square));
}

vec4 resolved_optical_slopes(vec4 phase_squared) {
	// A Gaussian rolls slope power into roughness before the shortest waves reach the pixel limit.
	vec4 gain = exp2(-phase_squared / (FFT_OPTICAL_HALF_GAIN_RADIANS * FFT_OPTICAL_HALF_GAIN_RADIANS));
	return max(vec4(0.0), gain - FFT_OPTICAL_MIN_GAIN) / (1.0 - FFT_OPTICAL_MIN_GAIN);
}

struct FftOpticalSlopes {
	vec2 swell;
	vec2 wind;
	vec2 chop;
	vec2 ripple;
	uint mask;
};

FftOpticalSlopes unused_fft_slopes() {
	return FftOpticalSlopes(vec2(0.0), vec2(0.0), vec2(0.0), vec2(0.0), 0u);
}

vec2 cached_fft_slope(vec2 parcel, float domain_m, float row, float blend,
		bool shared, uint bit, inout uint mask, inout vec2 sample_value) {
	if (!shared) return offshore_fft_slope(parcel, domain_m, row, blend);
	if ((mask & bit) == 0u) {
		sample_value = offshore_fft_slope(parcel, domain_m, row, blend);
		mask |= bit;
	}
	return sample_value;
}

vec3 filtered_fft_optics_cached(vec2 parcel, OffshoreFftFootprint footprint, float view_range,
		float wind_frequency, vec4 amplitude, inout FftOpticalSlopes cache) {
	if (all(lessThanEqual(amplitude * fft_band_contributions, vec4(0.0)))) return vec3(0.0);
	float wind_patch = smoothstep(0.0, FULL_RIPPLE_WIND_MPS, sea_wind_speed_mps);
	if (wind_patch > 0.0 && any(greaterThan(fft_band_contributions.zw, vec2(0.0)))
			&& fft_has_detail_bands(textureSize(fft_sea_field, 0)))
		amplitude *= mix(vec4(1.0), sea_optical_band_weights(parcel, footprint.longest_m, view_range), wind_patch);
	// The pixel footprint determines which spectral slopes are visible in the reflection.
	vec4 frequency = vec4(1.0, vec3(wind_frequency));
	vec4 slope_wavenumber = fft_peak_wavenumbers() * FFT_SLOPE_FREQUENCY_SCALE * frequency;
	vec4 resolved = resolved_optical_slopes(footprint.squared_m * slope_wavenumber * slope_wavenumber);
	// The atlas already contains the authored amplitude; only use the contribution as an on/off mask for texture reads.
	vec4 weight = amplitude * resolved * sign(fft_band_contributions) * frequency;
	float blend = fft_snapshot_timing.x;
	vec2 slope = vec2(0.0);
	if (weight.x > 0.0) slope += weight.x * cached_fft_slope(parcel, FFT_DOMAIN_M.x, 0.0, blend, true, 1u, cache.mask, cache.swell);
	vec2 wind_parcel = parcel * frequency.y;
	bool nominal = wind_frequency == 1.0;
	if (weight.y > 0.0) slope += weight.y * cached_fft_slope(wind_parcel, FFT_DOMAIN_M.y, FFT_TILE_ROWS, blend, nominal, 2u, cache.mask, cache.wind);
	if (weight.z > 0.0) slope += weight.z * cached_fft_slope(wind_parcel, fft_detail_scale_m.x, 2.0 * FFT_TILE_ROWS, blend, nominal, 4u, cache.mask, cache.chop);
	if (weight.w > 0.0) slope += weight.w * cached_fft_slope(wind_parcel, fft_detail_scale_m.y, 3.0 * FFT_TILE_ROWS, blend, nominal, 8u, cache.mask, cache.ripple);
	vec4 rms_slope = amplitude * fft_band_contributions * slope_wavenumber;
	float variance = dot(rms_slope * rms_slope, 1.0 - resolved * resolved);
	return vec3(slope, variance);
}

vec3 filtered_fft_optics(vec2 parcel, OffshoreFftFootprint footprint, float view_range, float wind_frequency, vec4 amplitude) {
	FftOpticalSlopes cache = unused_fft_slopes();
	return filtered_fft_optics_cached(parcel, footprint, view_range, wind_frequency, amplitude, cache);
}

vec3 offshore_fft_face_at_frequency(vec2 parcel, OffshoreFftFootprint footprint, float column_m, float view_range,
		float wind_frequency, vec3 wind_gains, inout FftOpticalSlopes cache) {
	float depth_gain = smoothstep(OFFSHORE_OPTICS_DEPTH_M.x, OFFSHORE_OPTICS_DEPTH_M.y, column_m);
	vec3 filtered = filtered_fft_optics_cached(parcel, footprint, view_range, wind_frequency,
			offshore_slope_amplitudes * vec4(1.0, wind_gains) * depth_gain, cache);
	mat2 to_world = mat2(inverse_surface_map.xy, inverse_surface_map.zw);
	vec2 mapped_slope = to_world * filtered.xy;
	mapped_slope *= min(1.0, MAX_DETAIL_SLOPE_GAIN * length(filtered.xy) / max(length(mapped_slope), 0.0001));
	return vec3(mapped_slope, filtered.z);
}

vec3 offshore_fft_face(vec2 parcel, OffshoreFftFootprint footprint, float column_m, float view_range,
		vec3 wind_gains, inout FftOpticalSlopes cache) {
	float frequency = optical_wind_frequency();
#ifdef OCEAN_HILL_COUPLING
	if (frequency != 1.0) {
		float coast = hill_wave_control_mask(parcel).x;
		if (coast <= 0.0) return offshore_fft_face_at_frequency(parcel, footprint, column_m, view_range, 1.0, wind_gains, cache);
		if (coast < 1.0) {
			vec3 open_water = offshore_fft_face_at_frequency(parcel, footprint, column_m, view_range, 1.0, wind_gains, cache);
			vec3 coupled = offshore_fft_face_at_frequency(parcel, footprint, column_m, view_range, frequency, wind_gains, cache);
			return mix(open_water, coupled, coast);
		}
	}
#endif
	return offshore_fft_face_at_frequency(parcel, footprint, column_m, view_range, frequency, wind_gains, cache);
}

float residual_wind_train_gain(float column_m) {
	vec2 gain = fft_band_gains().zw;
	float deep = smoothstep(OFFSHORE_OPTICS_DEPTH_M.x, OFFSHORE_OPTICS_DEPTH_M.y, column_m);
	// Only retire the old metre-scale normal trains where the shared geometry or its optical slopes supply their power.
	vec2 delivered = max(vec2(0.0), gain - offshore_slope_amplitudes.zw * (1.0 - deep));
	vec2 rms_slope = delivered * fft_band_contributions.zw * (TAU / fft_detail_scale_m.zw);
	return sqrt(max(0.0, 1.0 - dot(rms_slope, rms_slope) / WIND_TRAIN_SLOPE_POWER));
}
