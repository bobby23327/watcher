// Phase functions are scaled by 4π, so an isotropic phase is 1.
float cloud_hg(float cosine, float g) {
	float denominator = 1.0 + g * g - 2.0 * g * cosine;
	return (1.0 - g * g) / (denominator * sqrt(denominator));
}

float cloud_draine(float cosine, float g, float alpha) {
	float normalization = 1.0 + alpha * (1.0 + 2.0 * g * g) / 3.0;
	return cloud_hg(cosine, g) * (1.0 + alpha * cosine * cosine) / normalization;
}

float cloud_phase(float cosine, float anisotropy) {
	// Jendersie and d'Eon's fit for 10 µm water droplets. Bound the subpixel
	// forward peak for the game's finite sun disc and existing sky exposure.
	float mie = mix(cloud_hg(cosine, 0.98817669 * anisotropy),
			cloud_draine(cosine, 0.42436571 * anisotropy, 21.99552), 0.27210233);
	return mie / (1.0 + mie / 4.5);
}

vec3 cloud_phase_octaves(float cosine) {
	return vec3(0.55 + 0.42 * cloud_phase(min(cosine, 0.99998), 1.0),
			0.34 * cloud_phase(cosine, 0.5), 0.14 * cloud_phase(cosine, 0.25));
}

float cloud_multiple_scattering(float optical_depth, vec3 phase) {
	float quarter = exp(-0.25 * optical_depth);
	float half_depth = quarter * quarter;
	return dot(phase, vec3(half_depth * half_depth, half_depth, quarter));
}

float cloud_powder(float optical_depth) {
	return 0.83 + 0.32 * (1.0 - exp(-2.0 * optical_depth));
}
