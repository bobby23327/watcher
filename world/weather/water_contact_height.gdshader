shader_type canvas_item;
render_mode unshaded, blend_disabled;

void fragment() {
	// UV carries the linear height without the HDR canvas's vertex color conversion.
	COLOR = vec4(UV.x, 1.0, 0.0, 1.0);
}
