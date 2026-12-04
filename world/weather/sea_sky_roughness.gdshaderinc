#include "res://world/weather/sea_sky_direction.gdshaderinc"

const int SEA_SKY_ROUGHNESS_LEVELS = 4;
const float SEA_SKY_FIRST_FILTER_SIDE = 48.0;
const vec2 SEA_SKY_FILTER_SIZE = vec2(48.0, 90.0);

float sea_sky_level_side(int level) {
	return SEA_SKY_FIRST_FILTER_SIDE / float(1 << level);
}

float sea_sky_level_offset(int level) {
	return 2.0 * (SEA_SKY_FIRST_FILTER_SIDE - sea_sky_level_side(level));
}

vec2 sea_sky_level_uv(vec2 uv, int level) {
	float side = sea_sky_level_side(level);
	float offset = 2.0 * (SEA_SKY_FIRST_FILTER_SIDE - side);
	return (vec2(0.5, offset + 0.5) + clamp(uv, vec2(0.0), vec2(1.0)) * (side - 1.0)) / SEA_SKY_FILTER_SIZE;
}
