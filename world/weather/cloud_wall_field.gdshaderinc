#ifndef WATCHER_CLOUD_WALL_FIELD
#define WATCHER_CLOUD_WALL_FIELD

// xy = travel normal in XZ, z = plane in render kilometres, w = formation strength.
uniform vec4 cloud_wall_front = vec4(0.0);
// xy = chart minus render position in kilometres, z = cyclic animation seconds, w = seed phase.
uniform vec4 cloud_wall_motion = vec4(0.0);
const float CLOUD_WALL_BEND_KM = 0.44;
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

#endif
