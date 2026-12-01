#ifndef WATCHER_MARITIME_FAR_SEA
#define WATCHER_MARITIME_FAR_SEA

#include "res://world/weather/cloud_wall_lighting.gdshaderinc"

uniform bool maritime_far_sea_enabled = false;
uniform float maritime_sea_level_km = 0.0;

const float MARITIME_SEA_RADIUS_KM = 6371.0;
const vec2 MARITIME_SEA_CURVATURE_BLEND_KM = vec2(2.0, 4.0);
const vec2 MARITIME_SEA_HANDOFF_KM = vec2(6.5, 7.5);
const vec2 MARITIME_SEA_CLIP_HANDOFF = vec2(0.75, 0.92);
const float MARITIME_MIN_AIR_EYE_KM = 0.00001;

float maritime_tangent_km(float altitude_km) {
	return sqrt(max(0.0, altitude_km * (2.0 * MARITIME_SEA_RADIUS_KM + altitude_km)));
}

bool maritime_sea_hit(vec3 eye_km, vec3 ray, out float distance_km) {
	distance_km = 0.0;
	float altitude = eye_km.y - maritime_sea_level_km;
	if (!maritime_far_sea_enabled || altitude < MARITIME_MIN_AIR_EYE_KM || ray.y >= 0.0) { return false; }
	float radial = altitude * (2.0 * MARITIME_SEA_RADIUS_KM + altitude);
	float incoming = -(MARITIME_SEA_RADIUS_KM + altitude) * ray.y;
	float discriminant = incoming * incoming - radial;
	if (discriminant < 0.0) { return false; }
	// The near root would lose precision for downward rays very close to the sea.
	distance_km = radial / (incoming + sqrt(discriminant));
	return true;
}

float maritime_sea_drop_km(float horizontal_km) {
	if (horizontal_km <= MARITIME_SEA_CURVATURE_BLEND_KM.x) { return 0.0; }
	float distance_sq = horizontal_km * horizontal_km;
	float radius = MARITIME_SEA_RADIUS_KM;
	float drop = distance_sq / (radius + sqrt(max(0.0, radius * radius - distance_sq)));
	return drop * smoothstep(MARITIME_SEA_CURVATURE_BLEND_KM.x, MARITIME_SEA_CURVATURE_BLEND_KM.y, horizontal_km);
}

float maritime_far_sea_weight(float range_km) {
	return smoothstep(MARITIME_SEA_HANDOFF_KM.x, MARITIME_SEA_HANDOFF_KM.y, range_km);
}

vec3 maritime_far_sea_radiance(vec3 ray, vec2 point_km, float storm, float calm) {
	const vec3 horizon_sea_tint = vec3(0.86, 0.93, 0.96);
	return horizon_sea_tint * horizon_light(ray, storm, calm) * wall_sky_transmission(point_km);
}

#endif
