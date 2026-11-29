shader_type spatial;
// MODEL_PAINT_OPTICAL
render_mode unshaded, cull_disabled, depth_draw_never;

uniform vec2 breath;
uniform vec4 spray_pigment : source_color = vec4(0.83, 0.89, 0.91, 1.0);

void vertex() {
	vec3 across = normalize(vec3(INV_VIEW_MATRIX[0].x, 0.0, INV_VIEW_MATRIX[0].z));
	vec3 up = vec3(0.0, 1.0, 0.0);
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(vec4(across, 0.0), vec4(up, 0.0),
		vec4(cross(across, up), 0.0), MODEL_MATRIX[3]);
}

void fragment() {
	float height = 1.0 - UV.y;
	float rise = min(1.0, 0.13 + breath.x * 1.44);
	float crown = 1.0 - smoothstep(rise - 0.15, rise, height);
	float throat = smoothstep(0.008, 0.075 + 0.18 * breath.x, height);
	float bend = height * height * (0.12 + 0.18 * breath.x);
	float width = mix(0.027, 0.33, height) * (0.67 + 0.68 * breath.x);
	float arc = (UV.x - 0.5 - bend) / width;
	float edge = 1.0 - smoothstep(0.25, 1.0, abs(arc));
	float filaments = 0.74 + 0.17 * sin(UV.x * 83.0 + height * 33.0 - breath.x * 15.0)
		+ 0.09 * sin(UV.x * 191.0 - height * 38.0 + breath.x * 27.0);
	ALBEDO = spray_pigment.rgb;
	ALPHA = edge * crown * throat * filaments * breath.y * (1.0 - 0.31 * height);
}
