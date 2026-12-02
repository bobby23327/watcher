shader_type spatial;
render_mode cull_disabled, depth_draw_never;

uniform float split_width : hint_range(0.005, 0.12) = 0.026;

void fragment() {
	float x = UV.x;
	float grain_split = 0.48 + 0.115 * (x - 0.5) + 0.033 * sin(x * 22.0);
	float edge_taper = max(0.0, 1.0 - abs(x - 0.5) * 1.8);
	float width = split_width * edge_taper * (0.65 + 0.35 * sin(x * 43.0));
	float distance_to_split = abs(UV.y - grain_split);
	if (distance_to_split > width) {
		discard;
	}
	ALBEDO = mix(vec3(0.037, 0.025, 0.013), vec3(0.40, 0.265, 0.14),
		smoothstep(width * 0.32, width, distance_to_split));
	ROUGHNESS = 0.96;
}
