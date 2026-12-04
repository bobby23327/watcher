shader_type spatial;
render_mode cull_back, depth_draw_never;
#include "res://world/materials/impasto.gdshaderinc"

instance uniform vec3 compass_pivot;
instance uniform vec3 compass_axis = vec3(0.0, 0.9135, 0.4067);
instance uniform vec2 compass_gimbal = vec2(0.0);

vec3 rotate_axis(vec3 v, vec3 axis, float angle) {
	float c = cos(angle);
	float s = sin(angle);
	return v * c + cross(axis, v) * s + axis * dot(axis, v) * (1.0 - c);
}

void pivot_axis(inout vec3 p, inout vec3 n, vec3 pivot, vec3 axis, float angle) {
	p = pivot + rotate_axis(p - pivot, axis, angle);
	n = rotate_axis(n, axis, angle);
}

void vertex() {
	paint_position = VERTEX.zyx / BRUSH_TILE_METRES;
	paint_face = NORMAL.zyx;
	vec3 x = vec3(1.0, 0.0, 0.0);
	vec3 gimbal_fwd = normalize(cross(compass_axis, x));
	pivot_axis(VERTEX, NORMAL, compass_pivot, gimbal_fwd, -compass_gimbal.y);
	pivot_axis(VERTEX, NORMAL, compass_pivot, x, compass_gimbal.x);
}

void fragment() {
	PaintSample stroke = broad_oil_paint(0.22);
	float edge = pow(1.0 - clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0), 2.4);
	float reflected_stroke = 1.0 - smoothstep(0.0, 0.035, abs(UV.x * 4.0 - 1.43 + (UV.y * 4.0 - 1.55) * 0.24));
	float polish = reflected_stroke * smoothstep(0.35, 0.74, stroke.ridge);
	ALBEDO = mix(vec3(0.18, 0.31, 0.31), vec3(0.62, 0.78, 0.69), edge * 0.65 + polish * 0.24);
	ROUGHNESS = 0.19 + stroke.ridge * 0.14;
	SPECULAR = 0.68;
	EMISSION = vec3(0.072, 0.10, 0.092) * (edge * 0.31 + polish * 0.48);
	ALPHA = 0.046 + edge * 0.21 + polish * 0.025;
}
