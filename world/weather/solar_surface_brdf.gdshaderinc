// Burley diffuse and isotropic Smith-GGX, shared by the water surface and solid receivers.
float schlick_weight(float brdf_cosine) {
	float brdf_edge = 1.0 - brdf_cosine;
	float brdf_square = brdf_edge * brdf_edge;
	return brdf_square * brdf_square * brdf_edge;
}

float burley_diffuse(float brdf_nl, float brdf_nv, float brdf_lh, float brdf_roughness) {
	float brdf_retro = 2.0 * brdf_lh * brdf_lh * brdf_roughness - 0.5;
	return brdf_nl * (1.0 + brdf_retro * schlick_weight(brdf_nl)) * (1.0 + brdf_retro * schlick_weight(brdf_nv)) / PI;
}

float ggx_distribution(float brdf_nh, float brdf_alpha) {
	float brdf_radius = brdf_nh * brdf_alpha;
	float brdf_k = brdf_alpha / max(1e-8, 1.0 - brdf_nh * brdf_nh + brdf_radius * brdf_radius);
	return min(65504.0, brdf_k * brdf_k / PI);
}

vec3 ggx_reflection(vec4 brdf_cosines, float brdf_roughness, vec3 brdf_f0, float brdf_metallic) {
	float brdf_nl = brdf_cosines.x;
	float brdf_nv = brdf_cosines.y;
	float brdf_alpha = brdf_roughness * brdf_roughness;
	float brdf_masking = 0.5 / max(1e-5, mix(2.0 * brdf_nl * brdf_nv, brdf_nl + brdf_nv, brdf_alpha));
	float brdf_f90 = clamp(dot(brdf_f0, vec3(16.5)), brdf_metallic, 1.0);
	return brdf_nl * ggx_distribution(brdf_cosines.z, brdf_alpha) * brdf_masking * mix(brdf_f0, vec3(brdf_f90), schlick_weight(brdf_cosines.w));
}
