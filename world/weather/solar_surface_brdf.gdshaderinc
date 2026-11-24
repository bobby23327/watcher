// Burley diffuse and isotropic Smith-GGX, shared by the water surface and solid receivers.
float schlick_weight(float cosine) {
	float edge = 1.0 - cosine;
	float square = edge * edge;
	return square * square * edge;
}

float burley_diffuse(float nl, float nv, float lh, float roughness) {
	float retro = 2.0 * lh * lh * roughness - 0.5;
	return nl * (1.0 + retro * schlick_weight(nl)) * (1.0 + retro * schlick_weight(nv)) / PI;
}

float ggx_distribution(float nh, float alpha) {
	float radius = nh * alpha;
	float k = alpha / max(1e-8, 1.0 - nh * nh + radius * radius);
	return min(65504.0, k * k / PI);
}

vec3 ggx_reflection(vec4 cosines, float roughness, vec3 f0, float metallic) {
	float nl = cosines.x;
	float nv = cosines.y;
	float alpha = roughness * roughness;
	float masking = 0.5 / max(1e-5, mix(2.0 * nl * nv, nl + nv, alpha));
	float f90 = clamp(dot(f0, vec3(16.5)), metallic, 1.0);
	return nl * ggx_distribution(cosines.z, alpha) * masking * mix(f0, vec3(f90), schlick_weight(cosines.w));
}
