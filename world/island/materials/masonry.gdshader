shader_type spatial;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"
varying vec3 point;
varying float upward;
void vertex() {
	paint_position = (MODEL_MATRIX * vec4(VERTEX,1.0)).xyz / BRUSH_TILE_METRES;
	paint_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	point = VERTEX;
	upward = NORMAL.y;
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}
void fragment() {
	PaintSample paint = oil_paint();
	float mineral = paint.ridge;
	float variation = sin(point.x * 2.5 + sin(point.z * 1.7)) * sin(point.z * 1.2 + point.y * 0.47);
	float puddle = rain_ground.y * smoothstep(0.75 - rain_ground.y * 0.35, 0.88, variation) * smoothstep(0.73, 0.98, upward);
	NORMAL = bristle_normal(NORMAL, VIEW_MATRIX, paint, mix(0.8, 0.08, puddle));
	ALBEDO = broken_color(COLOR.rgb,paint.pigment) * (0.71 + 0.14 * mineral + 0.07 * variation) * (1.0 - puddle * 0.64);
	ROUGHNESS = mix(0.60 + mineral * 0.18, 0.095, puddle);
	SPECULAR = 0.62;
	rain_finish(surface_moisture(rain_face), 0.5 + 0.5 * variation, 0.44, ALBEDO, ROUGHNESS);
}
