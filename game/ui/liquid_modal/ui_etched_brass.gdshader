shader_type canvas_item;
render_mode unshaded, blend_mix;
#include "liquid_wavefront.gdshaderinc"

uniform vec2 u_cursor_uv = vec2(-2.0);
uniform float u_voltage_sag = 0.0;
uniform float u_panel_screen_height = 360.0;
uniform float u_rule_y = 0.38;
uniform vec4 brass : source_color = vec4(0.619608, 0.513725, 0.329412, 1.0);
uniform vec4 amber : source_color = vec4(0.941176, 0.658824, 0.345098, 1.0);

float rail(vec2 point, vec2 half_span, float width) {
	return rounded_box(point, half_span + width, width);
}

float frame_etch(vec2 point, float px) {
	vec2 extent = panel_half_size() - vec2(0.132);
	vec2 mirror = abs(point);
	vec2 corner = mirror - extent;
	float horiz = rail(vec2(mirror.x - 0.47 * extent.x, corner.y), vec2(0.43 * extent.x, 0.0), px);
	float vert = rail(vec2(corner.x, mirror.y - 0.53 * extent.y), vec2(0.0, 0.32 * extent.y), px);
	float crosshair = min(rail(corner, vec2(0.024, 0.0), px), rail(corner, vec2(0.0, 0.020), px));
	float tick_y = abs(mod(point.y + 0.022, 0.044) - 0.022);
	float tick = max(max(tick_y - px, abs(corner.x + 0.012) - 0.006), mirror.y - 0.077);
	return min(min(horiz, vert), min(crosshair, tick));
}

float divider(vec2 point, float px) {
	vec2 extent = panel_half_size() - vec2(0.158);
	vec2 rule = vec2(abs(point.x), point.y - (u_rule_y - 0.5));
	float line = rail(rule - vec2(extent.x * 0.52, 0.0), vec2(extent.x * 0.47, 0.0), px);
	float lozenge = dot(abs(rule), vec2(0.71)) - 0.006;
	return min(line, abs(lozenge) - px);
}

void fragment() {
	float px = 0.5 / max(u_panel_screen_height, 1.0);
	float d = min(frame_etch(liquid_point, px), divider(liquid_point, px));
	float aa = max(px * 0.6, fwidth(d) * 0.5);
	float stroke = 1.0 - smoothstep(-aa, aa, d);
	float front = layer_front(liquid_point, 0.07);
	float reveal = 1.0 - smoothstep(-0.027, 0.0, front);
	vec2 cursor = (u_cursor_uv * 2.0 - 1.0) * panel_half_size();
	vec2 offset = liquid_point - cursor;
	float tracking = exp(-19.0 * dot(offset, offset));
	float grazing = 1.0 - smoothstep(0.002, 0.030, abs(front + 0.012));
	float shimmer = min(0.80, grazing * 0.69 * (1.0 - reduce_motion) + tracking * 0.47);
	shimmer *= 1.0 - 0.87 * u_voltage_sag;
	COLOR = vec4(paper_light(mix(brass.rgb, amber.rgb, shimmer)), 0.83 * reveal * stroke);
}
