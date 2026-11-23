shader_type spatial;
render_mode cull_disabled, shadows_disabled, depth_draw_never, skip_vertex_transform;
varying flat float feather;

void vertex() {
	feather = INSTANCE_CUSTOM.w;
	float age = INSTANCE_CUSTOM.x;
	float phase = INSTANCE_CUSTOM.y + age * mix(4.4, 2.7, feather);
	vec2 axis = vec2(cos(phase), sin(phase));
	vec2 extent = vec2(mix(0.19, 0.24, feather), mix(0.034, 0.079, feather));
	extent.y *= 0.22 + 0.78 * abs(sin(phase * 1.43));
	vec3 eye = MODELVIEW_MATRIX[3].xyz;
	eye.xy += mat2(axis, vec2(-axis.y, axis.x)) * (VERTEX.xy * extent * INSTANCE_CUSTOM.z);
	VERTEX = eye;
	NORMAL = vec3(0.0, 0.5, 0.866);
}

void fragment() {
	float x = UV.x;
	float curve = 0.49 + 0.15 * sin(x * PI);
	float across = UV.y - curve;
	float taper = max(sin(PI * x), 0.0);
	float width = mix(0.22, 0.40, feather) * taper;
	float edge = 1.0 - smoothstep(width - 0.045, width + 0.02, abs(across));
	float barbs = 0.64 + 0.36 * sin(65.0 * x - 10.0 * abs(across));
	vec3 straw = mix(vec3(0.22, 0.14, 0.049), vec3(0.62, 0.46, 0.20), taper);
	vec3 plume = mix(vec3(0.84, 0.82, 0.73), vec3(0.30, 0.32, 0.32), abs(across) + x * x);
	ALBEDO = mix(straw, plume, feather);
	ROUGHNESS = 0.94;
	ALPHA = edge * COLOR.a * mix(1.0, barbs, feather);
}
