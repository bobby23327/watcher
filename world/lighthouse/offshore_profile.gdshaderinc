const float BEAM_REACH_M = 6500.0;
const float BEAM_PUPIL_M = 0.49;
const float BEAM_CORE_SLOPE = 0.042;
const float BEAM_HALO_SLOPE = 0.145;

vec3 beacon_face(vec3 axis, int face, int count) {
	if (face == 0) return axis;
	if (count == 2 || face == 2) return vec3(-axis.x, axis.y, -axis.z);
	vec2 side = vec2(-axis.z, axis.x);
	if (face == 3) side = -side;
	return vec3(side.x, axis.y, side.y);
}

float beacon_profile(float along, float perpendicular_sq) {
	float radius = BEAM_PUPIL_M + BEAM_HALO_SLOPE * along;
	if (perpendicular_sq >= radius * radius) return 0.0;
	float core = BEAM_PUPIL_M + BEAM_CORE_SLOPE * along;
	float halo = 1.0 - perpendicular_sq / (radius * radius);
	return 0.86 * exp(-perpendicular_sq / (core * core)) + 0.14 * halo * halo;
}

float beacon_extinction(float metres, float rain) {
	return exp(-mix(0.00013, 0.0046, rain) * metres);
}

float beacon_transmission(float along, float rain) {
	return beacon_extinction(along, rain) * pow(1.0 + along / 320.0, -0.76)
		* (1.0 - smoothstep(0.78 * BEAM_REACH_M, BEAM_REACH_M, along));
}

float beacon_irradiance(vec3 point, vec4 lens, vec4 axis) {
	vec3 delta = point - lens.xyz;
	float total = 0.0;
	for (int i = 0; i < int(lens.w); ++i) {
		vec3 direction = beacon_face(axis.xyz, i, int(lens.w));
		float along = dot(delta, direction);
		if (along <= 140.0 || along >= BEAM_REACH_M) continue;
		vec3 radial = delta - direction * along;
		float weight = beacon_profile(along, dot(radial, radial));
		if (weight > 0.0) total += weight * beacon_transmission(along, axis.w) * smoothstep(140.0, 265.0, along);
	}
	return total;
}
