const float BEAM_REACH_M = 6500.0;
const float BEAM_PUPIL_M = 0.49;
const float BEAM_CORE_SLOPE = 0.042;
const float BEAM_HALO_SLOPE = 0.145;
const vec2 BEAM_EXTINCTION_PER_M = vec2(0.00013, 0.0012);
const vec2 SEA_SPILL_SIDE_SLOPES = vec2(0.075, 0.30);
const float SEA_SPILL_DIP_SLOPE = 0.20;
const float SEA_SPILL_VERTICAL_SLOPE = 0.18;
const float SEA_SPILL_GAIN = 1.55;
const float BEAM_RECEIVER_START_M = 140.0;
const float BEAM_RECEIVER_FULL_M = 265.0;

vec3 beacon_face(vec3 axis, int face, int count) {
	if (face == 0) return axis;
	if (count == 2 || face == 2) return vec3(-axis.x, axis.y, -axis.z);
	vec2 side = vec2(-axis.z, axis.x);
	if (face == 3) side = -side;
	return vec3(side.x, axis.y, side.y);
}

vec2 beacon_profile_lobes(float along, float perpendicular_sq, float pupil) {
	float radius = pupil + BEAM_HALO_SLOPE * along;
	if (perpendicular_sq >= radius * radius) return vec2(0.0);
	float core = pupil + BEAM_CORE_SLOPE * along;
	float halo = 1.0 - perpendicular_sq / (radius * radius);
	return vec2(0.86 * exp(-perpendicular_sq / (core * core)) * (1.0 - smoothstep(0.65, 1.0, 1.0 - halo)),
		0.14 * halo * halo);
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
	float centre = 1.0 - smoothstep(0.035, 0.16, side);
	return SEA_SPILL_GAIN * crossbeam * exp(-vertical * vertical) * mix(0.55, 1.35, centre);
}

float beacon_face_irradiance(vec3 delta, vec3 direction, float rain, bool water_surface) {
	float along = dot(delta, direction);
	if (along <= BEAM_RECEIVER_START_M || along >= BEAM_REACH_M) return 0.0;
	vec3 radial = delta - direction * along;
	float weight = dot(beacon_profile_lobes(along, dot(radial, radial), BEAM_PUPIL_M), vec2(1.0));
	if (water_surface) weight += beacon_sea_spill(radial, direction, along);
	if (weight <= 0.0) return 0.0;
	return weight * beacon_transmission(along, rain) * smoothstep(BEAM_RECEIVER_START_M, BEAM_RECEIVER_FULL_M, along);
}

float beacon_irradiance(vec3 point, vec4 lens, vec4 axis, bool water_surface) {
	vec3 delta = point - lens.xyz;
	float total = 0.0;
	for (int i = 0; i < int(lens.w); ++i) {
		total += beacon_face_irradiance(delta, beacon_face(axis.xyz, i, int(lens.w)), axis.w, water_surface);
	}
	return total;
}
