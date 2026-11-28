shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled;
varying float height;

void vertex() {
	height = 0.5 + (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	ALBEDO = vec3(height, 1.0, 0.0);
}
