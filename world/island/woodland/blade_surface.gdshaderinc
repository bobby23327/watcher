uniform sampler2D blade_detail : filter_linear_mipmap_anisotropic, repeat_disable;

void shade_blade(vec2 uv, inout vec3 pigment, inout float roughness, inout float thinness) {
	vec3 tissue = texture(blade_detail, uv).rgb;
	float resolved = 1.0 - smoothstep(0.10, 0.60, fwidth(uv.x));
	pigment *= 1.0 + (tissue.r - 0.48) * (0.55 * resolved);
	pigment = mix(pigment, pigment * vec3(1.14, 1.07, 0.89), tissue.g * resolved);
	thinness = mix(0.21, 0.46, tissue.g * resolved) - 0.055 * tissue.b * resolved;
	roughness = 0.87 - 0.13 * tissue.b * resolved;
}
