uniform sampler2D fft_slope_variation : hint_default_black, repeat_enable, filter_linear_mipmap;
uniform float slope_variation_strength : hint_range(0.0, 1.0) = 0.65;
uniform float slope_variation_period_m : hint_range(32.0, 512.0) = 160.0;
uniform float slope_variation_range_m : hint_range(4.0, 200.0) = 50.0;
uniform float slope_variation_power : hint_range(0.25, 2.0) = 0.4;

vec4 sea_optical_band_weights(vec2 parcel, float pixel_span, float view_range) {
	if (slope_variation_strength <= 0.0) return vec4(1.0);
	float side = float(textureSize(fft_slope_variation, 0).x);
	float lod = log2(max(1.0, side * pixel_span / slope_variation_period_m));
	vec2 uv = parcel / slope_variation_period_m + 0.5 / side;
	float patch = textureLod(fft_slope_variation, uv, lod).r;
	float radius = clamp(view_range / slope_variation_range_m, 0.0, 1.0);
	float weight = slope_variation_strength * patch * pow(radius, slope_variation_power);
	// Independent short trains contribute up to twice their original slope power in rough patches.
	const float SHORT_TRAIN_AMPLITUDE = 1.41421356;
	return mix(vec4(1.0), vec4(0.0, 0.0, SHORT_TRAIN_AMPLITUDE, SHORT_TRAIN_AMPLITUDE), weight);
}
