// Smith single-direction masking for a Gaussian slope distribution (Walter et al., EGSR 2007, eq. 27).
float sea_beckmann_g1(float cosine, float rms_slope) {
	float sine_sq = max(0.0, 1.0 - cosine * cosine);
	float projected_variance = rms_slope * rms_slope * sine_sq;
	if (cosine * cosine >= 2.56 * projected_variance) return 1.0;
	float a = cosine * inversesqrt(max(projected_variance, 1e-12));
	float a_sq = a * a;
	return (3.535 * a + 2.181 * a_sq) / (1.0 + 2.276 * a + 2.577 * a_sq);
}

vec3 sea_beckmann_reflection(vec4 cosines, float roughness, vec3 f0) {
	if (cosines.x <= 0.0 || cosines.y <= 0.0 || cosines.z <= 0.0) return vec3(0.0);
	const float SOLAR_ANGULAR_RADIUS_RAD = 0.00465;
	float alpha = roughness * roughness;
	float variance = alpha * alpha + SOLAR_ANGULAR_RADIUS_RAD * SOLAR_ANGULAR_RADIUS_RAD;
	float nh2 = cosines.z * cosines.z;
	float tangent2 = (1.0 - nh2) / max(nh2, 1e-8);
	float distribution = exp(-tangent2 / variance) / (PI * variance * max(nh2 * nh2, 1e-8));
	float rms = sqrt(variance);
	float masking = sea_beckmann_g1(cosines.x, rms) * sea_beckmann_g1(cosines.y, rms);
	vec3 fresnel = mix(f0, vec3(1.0), schlick_weight(cosines.w));
	return fresnel * (distribution * masking / max(4.0 * cosines.y, 1e-5));
}

vec3 sea_facet_reflection(vec4 cosines, float roughness, vec3 f0, float metallic, float open_face) {
	const float GAUSSIAN_CLEAR_WATER_FRACTION = 0.58;
	vec3 ggx = ggx_reflection(cosines, roughness, f0, metallic);
	float gaussian = open_face * GAUSSIAN_CLEAR_WATER_FRACTION;
	if (gaussian <= 0.0) return ggx;
	return mix(ggx, sea_beckmann_reflection(cosines, roughness, f0), gaussian);
}

vec3 sea_facet_scatter(vec4 cosines, float open_column, float near_rim) {
	const float FACE_SCATTER_FRACTION = 0.15;
	const float RIM_SCATTER_FRACTION = 0.32;
	float incident = cosines.x * sea_surface_transmission(cosines.x);
	float normal_view = cosines.y * cosines.y;
	float body = incident * sea_surface_transmission(cosines.y) * (0.5 + 0.5 * normal_view);
	// Wet bubbles receive a near-field backlight fringe; both lobes use the actual shadowed irradiance.
	float grazing = 1.0 - cosines.y;
	float rim = grazing * grazing * grazing * (1.0 - cosines.w * cosines.w) * cosines.x;
	return (SEA_CLEAR_SCATTER * (FACE_SCATTER_FRACTION * body * open_column)
			+ SEA_AERATED_SCATTER * (RIM_SCATTER_FRACTION * rim * near_rim)) / PI;
}
