// The particle's custom data also carries the water parcel and age, so kind and size share one channel.
const float WIND_TRAIL_SIZE_OFFSET = -1.0;
const float RETURN_SPLASH_SIZE_OFFSET = 1.0;
const float WAVELET_SPLASH_SIZE_OFFSET = 3.0;
const vec2 WAVELET_TONGUE_STRENGTH = vec2(0.46, 0.84);

bool is_wind_trail(float encoded_size) {
	return encoded_size <= WIND_TRAIL_SIZE_OFFSET;
}

bool is_return_splash(float encoded_size) {
	return encoded_size >= RETURN_SPLASH_SIZE_OFFSET && encoded_size < WAVELET_SPLASH_SIZE_OFFSET;
}

bool is_wavelet_splash(float encoded_size) {
	return encoded_size >= WAVELET_SPLASH_SIZE_OFFSET;
}

float spray_size(float encoded_size) {
	if (is_wind_trail(encoded_size)) return WIND_TRAIL_SIZE_OFFSET - encoded_size;
	if (is_return_splash(encoded_size)) return encoded_size - RETURN_SPLASH_SIZE_OFFSET;
	return abs(encoded_size);
}
