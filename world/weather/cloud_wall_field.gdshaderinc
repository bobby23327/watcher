#ifndef WATCHER_CLOUD_WALL_FIELD
#define WATCHER_CLOUD_WALL_FIELD

// xy = travel normal in XZ, z = plane in render kilometres, w = formation strength.
uniform vec4 cloud_wall_front = vec4(0.0);
// xy = chart minus render position in kilometres, z = cyclic animation seconds, w = seed phase.
uniform vec4 cloud_wall_motion = vec4(0.0);
const float CLOUD_WALL_BEND_KM = 0.44;
const float CLOUD_WALL_TOWER_RELIEF_KM = 3.15;
const float CLOUD_WALL_LOOP_SECONDS = 4096.0;

float cloud_wall_bend(vec2 render_xz_km) {
	vec2 normal = cloud_wall_front.xy;
	float along = dot(render_xz_km + cloud_wall_motion.xy, vec2(-normal.y, normal.x));
	float phase = cloud_wall_motion.w * 6.28318530718;
	return 0.32 * sin(0.69 * along + phase) + 0.12 * sin(2.05 * along - 2.0 * phase);
}

float cloud_wall_depth(vec2 render_xz_km) {
	return cloud_wall_front.z - dot(cloud_wall_front.xy, render_xz_km) + cloud_wall_bend(render_xz_km);
}

float cloud_wall_footprint(vec2 render_xz_km) {
	float plane = cloud_wall_front.z - dot(cloud_wall_front.xy, render_xz_km);
	if (plane <= -0.08 - CLOUD_WALL_BEND_KM) { return 0.0; }
	if (plane >= 0.24 + CLOUD_WALL_BEND_KM) { return 1.0; }
	return smoothstep(-0.08, 0.24, plane + cloud_wall_bend(render_xz_km));
}

float cloud_wall_cover(vec2 render_xz_km) {
	if (cloud_wall_front.w <= 0.0) { return 0.0; }
	return cloud_wall_front.w * cloud_wall_footprint(render_xz_km);
}

float cloud_wall_entrainment(vec3 point_km) {
	if (cloud_wall_front.w <= 0.0) { return 0.0; }
	const vec2 tower_heights_km = vec2(0.35, 3.0);
	const float shelf_lead_km = 0.55;
	const float entrainment_width_km = 1.4;
	float tower = smoothstep(tower_heights_km.x, tower_heights_km.y, point_km.y);
	float leading_km = mix(shelf_lead_km, CLOUD_WALL_TOWER_RELIEF_KM, tower);
	float start_km = -leading_km - entrainment_width_km;
	float planar = cloud_wall_front.z - dot(cloud_wall_front.xy, point_km.xz);
	if (planar <= start_km - CLOUD_WALL_BEND_KM) { return 0.0; }
	if (planar >= -shelf_lead_km + CLOUD_WALL_BEND_KM) { return cloud_wall_front.w; }
	float depth = planar + cloud_wall_bend(point_km.xz);
	return cloud_wall_front.w * smoothstep(start_km, -shelf_lead_km, depth);
}

#endif
