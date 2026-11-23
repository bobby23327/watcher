uniform vec3 solar_direction = vec3(0.0, 0.358, 0.934);

float sky_daylight() {
	return smoothstep(-0.18, 0.24, solar_direction.y);
}

float twilight() {
	return smoothstep(-0.24, -0.04, solar_direction.y) * (1.0 - smoothstep(0.02, 0.27, solar_direction.y));
}

vec3 horizon_light(vec3 ray, float squall, float anomaly) {
	float day = sky_daylight();
	vec3 horizon = mix(vec3(0.024,0.040,0.063), vec3(0.49,0.58,0.63), day);
	horizon = mix(horizon, vec3(0.156,0.204,0.25), twilight() * 0.95);
	float facing = pow(max(0.0, dot(ray, solar_direction)), 3.0);
	horizon += vec3(0.71,0.27,0.07) * facing * twilight() * (1.0-squall) * (1.0-anomaly);
	return horizon * (1.0 - 0.36*squall - 0.19*anomaly);
}

vec3 maritime_atmosphere(vec3 ray, float storm, float calm) {
	float day = sky_daylight();
	vec3 zenith = mix(vec3(0.0028, 0.006, 0.017), vec3(0.035, 0.12, 0.28), day);
	zenith = mix(zenith, vec3(0.09, 0.125, 0.16) * (0.12 + 0.88 * day), storm * 0.85);
	zenith = mix(zenith, vec3(0.091, 0.173, 0.19) * (0.10 + 0.90 * day), calm * 0.79);
	return mix(zenith, horizon_light(ray, storm, calm), exp(-max(ray.y, 0.0) * 6.4));
}
