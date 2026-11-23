shader_type spatial;
render_mode unshaded, blend_add, cull_disabled, depth_draw_never;

uniform vec4 halo_color : source_color = vec4(1.0, 0.32, 0.06, 1.0);

void vertex() {
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
}

void fragment() {
	float radius = length(UV * 2.0 - 1.0);
	ALBEDO = halo_color.rgb;
	ALPHA = halo_color.a * pow(max(0.0, 1.0 - radius), 3.0);
}
