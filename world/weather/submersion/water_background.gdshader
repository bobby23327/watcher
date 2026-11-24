shader_type sky;
render_mode disable_fog;

uniform vec4 scatter_color : source_color;

void sky() {
	COLOR = scatter_color.rgb;
}
