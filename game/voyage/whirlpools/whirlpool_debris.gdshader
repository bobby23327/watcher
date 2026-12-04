shader_type spatial;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx;

varying vec4 v_custom;

void vertex() {
	v_custom = INSTANCE_CUSTOM;
}

void fragment() {
	// v_custom.x: 0 = dark wet kelp frond, 1 = weathered driftwood chip; v_custom.y: fade.
	vec3 kelp = vec3(0.065, 0.105, 0.068);
	vec3 wood = vec3(0.18, 0.145, 0.105);
	ALBEDO = mix(kelp, wood, v_custom.x);
	ROUGHNESS = mix(0.28, 0.52, v_custom.x);
	SPECULAR = 0.42;
	ALPHA = clamp(v_custom.y, 0.0, 1.0);
}
