const float BEAM_REACH_M = 6500.0;
const float BEAM_PUPIL_M = 0.49;
const float BEAM_CORE_SLOPE = 0.042;
const float BEAM_HALO_SLOPE = 0.145;
const vec2 BEAM_EXTINCTION_PER_M = vec2(0.00013, 0.0012);
const vec2 SEA_SPILL_SIDE_SLOPES = vec2(0.075, 0.36);
const float SEA_SPILL_DIP_SLOPE = 0.20;
const float SEA_SPILL_VERTICAL_SLOPE = 0.18;
const float SEA_SPILL_GAIN = 1.55;

vec3 beacon_face(vec3 axis, int face, int count) {
	if (face == 0) return axis;
	if (count == 2 || face == 2) return vec3(-axis.x, axis.y, -axis.z);
	vec2 side = vec2(-axis.z, axis.x);
	if (face == 3) side = -side;
	return vec3(side.x, axis.y, side.y);
}

float beacon_profile(float along, float perpendicular_sq, float pupil) {
	float radius = pupil + BEAM_HALO_SLOPE * along;
	if (perpendicular_sq >= radius * radius) return 0.0;
	float core = pupil + BEAM_CORE_SLOPE * along;
	float halo = 1.0 - perpendicular_sq / (radius * radius);
	return 0.86 * exp(-perpendicular_sq / (core * core)) + 0.14 * halo * halo;
}

float beacon_transmittance(float metres, float rain) {
	return exp(-mix(BEAM_EXTINCTION_PER_M.x, BEAM_EXTINCTION_PER_M.y, rain) * metres);
}

float beacon_transmission(float along, float rain) {
	return beacon_transmittance(along, rain) * pow(1.0 + along / 320.0, -0.76)
		* (1.0 - smoothstep(0.78 * BEAM_REACH_M, BEAM_REACH_M, along));
}

float beacon_sea_spill(vec3 radial, vec3 direction, float along) {
	// The shallow edge of the downlight still reaches water beyond the local spotlight.
	float side = abs(dot(radial.xz, vec2(-direction.z, direction.x))) / along;
	if (side >= SEA_SPILL_SIDE_SLOPES.y) return 0.0;
	float crossbeam = 1.0 - smoothstep(SEA_SPILL_SIDE_SLOPES.x, SEA_SPILL_SIDE_SLOPES.y, side);
	float vertical = (radial.y / along + SEA_SPILL_DIP_SLOPE) / SEA_SPILL_VERTICAL_SLOPE;
	return SEA_SPILL_GAIN * crossbeam * exp(-vertical * vertical);
}

float beacon_irradiance(vec3 point, vec4 lens, vec4 axis, bool water_surface) {
	vec3 delta = point - lens.xyz;
	float total = 0.0;
	for (int i = 0; i < int(lens.w); ++i) {
		vec3 direction = beacon_face(axis.xyz, i, int(lens.w));
		float along = dot(delta, direction);
		if (along <= 140.0 || along >= BEAM_REACH_M) continue;
		vec3 radial = delta - direction * along;
		float weight = beacon_profile(along, dot(radial, radial), BEAM_PUPIL_M);
		if (water_surface) weight += beacon_sea_spill(radial, direction, along);
		if (weight > 0.0) total += weight * beacon_transmission(along, axis.w) * smoothstep(140.0, 265.0, along);
	}
	return total;
}
