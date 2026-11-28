#ifndef OFFSHORE_FOAM_BAND_RESPONSE
#define OFFSHORE_FOAM_BAND_RESPONSE
const vec4 BAND_AREA_SQUARED_ONSET = vec4(0.76, 0.81, 0.85, 0.90);
const vec4 BAND_SPILL_WEIGHTS = vec4(0.32, 0.44, 0.50, 0.42);
const vec4 BAND_FILM_SUPPLY_PER_SECOND = vec4(1.1, 1.5, 2.0, 2.6);
const vec4 BAND_FILM_LOSS_PER_SECOND = vec4(0.65, 0.95, 1.45, 2.10);

vec4 offshore_band_births(vec4 compression, float facing, float cell_m) {
	vec4 area = clamp(1.0 - compression, vec4(0.0), vec4(1.0));
	vec4 birth = smoothstep(vec4(0.0), vec4(0.22), BAND_AREA_SQUARED_ONSET - area * area) * BAND_SPILL_WEIGHTS;
	birth.zw *= 1.0 - smoothstep(vec2(0.65, 0.30), vec2(1.5, 0.70), vec2(cell_m));
	return birth * facing;
}

vec4 offshore_band_step(vec4 previous, vec4 births, float erosion, float seconds) {
	vec4 supply = births * BAND_FILM_SUPPLY_PER_SECOND;
	vec4 rate = supply + BAND_FILM_LOSS_PER_SECOND * mix(0.88, 1.12, erosion);
	return mix(supply / rate, previous, exp(-rate * seconds));
}

float offshore_band_union(vec4 concentrations) {
	// Independent crests can arrive at different times. Multiply their clear fractions to count shared coverage once.
	vec4 clear = 1.0 - clamp(concentrations, vec4(0.0), vec4(1.0));
	return 1.0 - clear.x * clear.y * clear.z * clear.w;
}
#endif
