#include "res://world/weather/cloud_wall_field.gdshaderinc"

// The shelf blocks the overhead sky and can shade sunward water before reaching it.
const float WALL_SHELF_BASE_KM = 0.18;
const float WALL_GRAZING_SLOPE = 0.06;
const float WALL_DIFFUSE_TRANSMISSION = 0.004;

float wall_sky_transmission(vec2 position_km) {
	if (cloud_wall_front.w <= 0.0) { return 1.0; }
	return mix(1.0, WALL_DIFFUSE_TRANSMISSION, cloud_wall_cover(position_km));
}

float wall_beam_transmission(vec3 surface_m, vec3 to_light) {
	vec3 point = surface_m * 0.001;
	float overhead = cloud_wall_cover(point.xz);
	if (overhead >= 1.0) { return 0.0; }
	float distance_km = max(0.0, WALL_SHELF_BASE_KM - point.y) / max(to_light.y, WALL_GRAZING_SLOPE);
	float projected = cloud_wall_cover(point.xz + distance_km * to_light.xz);
	return 1.0 - max(overhead, projected);
}
