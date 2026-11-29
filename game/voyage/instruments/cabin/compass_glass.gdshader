shader_type spatial;
render_mode cull_back, depth_draw_never;
#include "res://world/materials/impasto.gdshaderinc"

void vertex() {
	paint_position = VERTEX.zyx / BRUSH_TILE_METRES;
	paint_face = NORMAL.zyx;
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
