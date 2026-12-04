shader_type canvas_item;
render_mode unshaded, blend_mix;
#include "liquid_wavefront.gdshaderinc"

uniform sampler2D ink_atlas : filter_linear, repeat_enable;
uniform float signal_integrity = 1.0;
uniform float u_signal_phase = 0.0;

void fragment() {
	// Forward+ supplies native MSDF coverage in COLOR before running this fragment.
	float front = layer_front(liquid_point, 0.10);
	vec2 pixel = FRAGCOORD.xy;
	float fibre = texture(ink_atlas, pixel * (1.0 / 512.0)).g;
	float boundary = front + (fibre - 0.5) * 0.016;
	float reveal = 1.0 - smoothstep(-0.035, -0.002, boundary);
	float line = sin(floor(liquid_point.y * 186.0) * 2.41 + u_signal_phase);
	float tearing = smoothstep(0.74, 0.99, line) * smoothstep(0.28, 0.80, fibre);
	float radio = 1.0 - (1.0 - signal_integrity) * tearing * 0.54;
	COLOR = vec4(paper_light(COLOR.rgb), COLOR.a * reveal * radio);
}
