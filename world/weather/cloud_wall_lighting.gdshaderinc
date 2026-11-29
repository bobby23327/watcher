#ifndef WATCHER_CLOUD_WALL_LIGHTING
#define WATCHER_CLOUD_WALL_LIGHTING

#include "res://world/weather/cloud_wall_field.gdshaderinc"

const float WALL_SHELF_BASE_KM = 0.18;
const float WALL_GRAZING_SLOPE = 0.06;
const float WALL_DIFFUSE_TRANSMISSION = 0.20;
const float WALL_DIFFUSE_FADE_KM = 0.50;

float wall_sky_transmission(vec2 position_km) {
	if (cloud_wall_front.w <= 0.0) { return 1.0; }
	float planar = cloud_wall_front.z - dot(position_km, cloud_wall_front.xy);
	if (planar <= -CLOUD_WALL_BEND_KM) { return 1.0; }
	if (planar >= WALL_DIFFUSE_FADE_KM + CLOUD_WALL_BEND_KM) {
		return 1.0 - (1.0 - WALL_DIFFUSE_TRANSMISSION) * cloud_wall_front.w;
	}
	float shade = smoothstep(0.0, WALL_DIFFUSE_FADE_KM, planar + cloud_wall_bend(position_km));
	return 1.0 - (1.0 - WALL_DIFFUSE_TRANSMISSION) * (cloud_wall_front.w * shade);
}

float wall_penumbra_cover(vec2 position_km) {
	float cover = cloud_wall_footprint(position_km);
	if (cover <= 0.0 || cover >= 1.0) { return cloud_wall_front.w * cover; }
	vec2 tangent = vec2(-cloud_wall_front.y, cloud_wall_front.x);
	float along = dot(position_km + cloud_wall_motion.xy, tangent);
	float phase = cloud_wall_motion.w * 6.2831853;
	float fringe = sin(9.3 * along + phase + 1.4 * sin(3.8 * along - phase));
	fringe += 0.45 * sin(21.2 * along - phase);
	return cloud_wall_front.w * clamp(cover + 0.33 * cover * (1.0 - cover) * fringe, 0.0, 1.0);
}

float wall_beam_transmission(vec3 surface_m, vec3 to_light) {
	vec3 point = surface_m * 0.001;
	float overhead = wall_penumbra_cover(point.xz);
	if (overhead >= 1.0) { return 0.0; }
	float distance_km = max(0.0, WALL_SHELF_BASE_KM - point.y) / max(to_light.y, WALL_GRAZING_SLOPE);
	float projected = wall_penumbra_cover(point.xz + distance_km * to_light.xz);
	return 1.0 - max(overhead, projected);
}

#endif
