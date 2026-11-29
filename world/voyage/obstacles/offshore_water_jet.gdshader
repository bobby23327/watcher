shader_type spatial;
render_mode blend_mix, depth_prepass_alpha, cull_disabled, shadows_disabled;

uniform float jet_age = 0.0;
uniform float strength = 0.0;

void fragment() {
	float lift = UV.y + jet_age * 2.7;
	float ribbons = 0.5 + 0.5 * sin(UV.x * 56.55 + sin(lift * 11.0) + lift * 16.0);
	float breakup = smoothstep(0.12, 0.84, ribbons);
	float curtain = smoothstep(0.0, 0.13, UV.y) * (1.0 - smoothstep(0.58, 1.0, UV.y));
	ALBEDO = mix(vec3(0.32, 0.58, 0.64), vec3(0.86, 0.94, 0.92), breakup);
	ROUGHNESS = mix(0.19, 0.56, breakup);
	ALPHA = curtain * (0.26 + 0.65 * breakup) * strength;
}
