// Broad value groups follow the angle of the real light. Keep a continuous slope inside
// each group so a rounded surface still turns and a moving light crosses it smoothly.
vec3 painted_diffuse_tint(float mp_cosine, float mp_amount) {
	float mp_middle = smoothstep(0.19, 0.44, mp_cosine);
	float mp_light_plane = smoothstep(0.57, 0.83, mp_cosine);
	float mp_value = 0.34 * mp_cosine + 0.23 * mp_middle + 0.48 * mp_light_plane;
	float mp_gain = mp_value / max(mp_cosine, 0.001);
	vec3 mp_plane_tint = mix(vec3(0.78, 0.94, 1.07), vec3(1.12, 1.03, 0.90), mp_light_plane);
	return mix(vec3(1.0), mp_gain * mp_plane_tint, mp_amount);
}

vec3 painted_sky_pigment(vec3 mp_sky, float mp_sun_height, float mp_amount) {
	// A cool ground remains visible under diffuse daylight. Warm incident sky reduces
	// the glaze, and a dark or occluded surface cannot acquire a new light source.
	float mp_peak = max(max(mp_sky.r, mp_sky.g), max(mp_sky.b, 0.0001));
	float mp_blue = smoothstep(-0.10, 0.24, (mp_sky.b - mp_sky.r) / mp_peak);
	float mp_daylight = smoothstep(-0.12, 0.08, mp_sun_height);
	float mp_ground = mix(0.42, 1.0, mp_blue) * mp_daylight * mp_amount;
	return mp_sky * mix(vec3(1.0), vec3(0.27, 0.85, 1.16), mp_ground);
}
