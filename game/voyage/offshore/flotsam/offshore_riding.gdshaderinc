#include "res://world/weather/offshore_float_surface.gdshaderinc"

varying vec3 piece;
varying vec3 piece_normal;
varying float freeboard;
varying float phase;
varying float coverage;

void vertex() {
	piece = VERTEX;
	piece_normal = NORMAL;
	phase = INSTANCE_CUSTOM.y;
	coverage = INSTANCE_CUSTOM.x;
	vec4 anchor = MODEL_MATRIX[3];
	// Close hulls can use their physics height, so the hook and steel contact match the visible silhouette.
	float water = INSTANCE_CUSTOM.z;
	if (INSTANCE_CUSTOM.w < 1.0) {
		water = mix(offshore_float_height(anchor.xz), water, INSTANCE_CUSTOM.w);
	}
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	freeboard = world.y;
	world.y += water;
	VERTEX = (VIEW_MATRIX * vec4(world, 1.0)).xyz;
	NORMAL = normalize(mat3(VIEW_MATRIX) * MODEL_NORMAL_MATRIX * NORMAL);
}
