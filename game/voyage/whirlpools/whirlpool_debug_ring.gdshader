shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_disabled, unshaded;

varying vec4 v_color;

void vertex() {
	v_color = INSTANCE_CUSTOM;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	float ring = smoothstep(0.955, 0.975, r) * (1.0 - smoothstep(0.990, 1.0, r));
	if (ring <= 0.01) discard;
	ALBEDO = v_color.rgb;
	ALPHA = ring * v_color.a;
}
