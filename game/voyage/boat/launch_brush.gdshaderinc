#include "res://world/materials/impasto.gdshaderinc"

varying vec3 launch_point;

void vertex() {
	launch_point = VERTEX;
	// The first brush axis follows the keel. Each moving mesh keeps its own painted surface.
	paint_position = VERTEX.zyx / BRUSH_TILE_METRES;
	paint_face = NORMAL.zyx;
}

PaintSample launch_strokes(float tile_m) {
	PaintSample stroke = broad_oil_paint(tile_m);
	stroke.slope = stroke.slope.zyx;
	return stroke;
}
