#include "res://world/weather/launch_stations.gdshaderinc"

uniform mat4 launch_hull_from_world = mat4(0.0);
uniform mat4 launch_curtain_from_world = mat4(0.0);
uniform vec3 launch_curtain_footprint;

const float LAUNCH_WATER_OVERLAP_M = 0.018;
const float LAUNCH_GUNWALE_OVERLAP_M = 0.075;
const float LAUNCH_CONTACT_REACH_M = 0.58;

struct LaunchWaterline {
	vec2 local_xz;
	vec2 outward;
	float edge_m;
	float wet_side;
	bool clipped;
};

float launch_half_beam(vec3 p, out float keel, out float sheer) {
	int aft = 1;
	while (aft < LAUNCH_STATIONS-1 && p.z > LAUNCH_STATION_Z[aft]) aft++;
	float t = (p.z - LAUNCH_STATION_Z[aft-1]) / (LAUNCH_STATION_Z[aft] - LAUNCH_STATION_Z[aft-1]);
	int fore = (aft-1) * LAUNCH_STRAKES_PER_SIDE;
	aft *= LAUNCH_STRAKES_PER_SIDE;
	vec2 lower = mix(LAUNCH_SECTION[fore], LAUNCH_SECTION[aft], t);
	keel = lower.y;
	int rim = LAUNCH_STRAKES_PER_SIDE - 1;
	vec2 gunwale = mix(LAUNCH_SECTION[fore+rim], LAUNCH_SECTION[aft+rim], t);
	sheer = gunwale.y;
	if (p.y <= keel) return lower.x;
	if (p.y >= sheer) return gunwale.x;
	for (int i = 1; i < LAUNCH_STRAKES_PER_SIDE; i++) {
		vec2 upper = mix(LAUNCH_SECTION[fore+i], LAUNCH_SECTION[aft+i], t);
		if (p.y <= upper.y) {
			// The glTF plating splits each quad diagonally; follow that seam at this station.
			vec2 seam = p.x >= 0.0 ? mix(LAUNCH_SECTION[fore+i-1], LAUNCH_SECTION[aft+i], t)
					: mix(LAUNCH_SECTION[fore+i], LAUNCH_SECTION[aft+i-1], t);
			return p.y <= seam.y ? mix(lower.x, seam.x, (p.y-lower.y) / max(seam.y-lower.y, 0.000001))
					: mix(seam.x, upper.x, (p.y-seam.y) / max(upper.y-seam.y, 0.000001));
		}
		lower = upper;
	}
	return gunwale.x;
}

LaunchWaterline sample_launch_waterline(vec3 world_point, float reach) {
	LaunchWaterline line = LaunchWaterline(vec2(0.0), vec2(0.0), LAUNCH_CONTACT_REACH_M, 0.0, false);
	if (launch_hull_from_world[3].w == 0.0) return line;
	vec3 p = (launch_hull_from_world * vec4(world_point, 1.0)).xyz;
	vec2 ends = vec2(LAUNCH_STATION_Z[0], LAUNCH_STATION_Z[LAUNCH_STATIONS-1]);
	float end_gap = max(ends.x - p.z, p.z - ends.y);
	if (end_gap > reach || abs(p.x) > LAUNCH_MAX_HALF_BEAM + reach) return line;
	float keel, sheer;
	float beam = launch_half_beam(vec3(p.xy, clamp(p.z, ends.x, ends.y)), keel, sheer);
	float side_gap = abs(p.x) - beam;
	float edge = max(side_gap, end_gap);
	// Keep a narrow band of water under the plating and carry it under the cap when a crest reaches the rail.
	float overlap = mix(LAUNCH_WATER_OVERLAP_M, LAUNCH_GUNWALE_OVERLAP_M, smoothstep(sheer - 0.07, sheer + 0.06, p.y));
	line.clipped = p.y > keel && edge < -min(overlap, beam * 0.5);
	line.edge_m = length(max(vec2(side_gap, end_gap), vec2(0.0))) + min(0.0, edge);
	line.wet_side = smoothstep(keel, keel + 0.10, p.y) * (1.0 - smoothstep(sheer + 0.025, sheer + 0.24, p.y));
	line.local_xz = p.xz;
	line.outward = side_gap >= end_gap ? vec2(sign(p.x), 0.0) : vec2(0.0, sign(p.z));
	return line;
}

bool inside_launch_curtain(vec3 world_point) {
	if (launch_curtain_from_world[3].w == 0.0) return false;
	vec2 point = abs((launch_curtain_from_world * vec4(world_point, 1.0)).xz);
	vec3 rim = launch_curtain_footprint;
	return all(lessThan(point, rim.xy)) && point.x + point.y < rim.x + rim.y - rim.z;
}

bool inside_launch(vec3 world_point) {
	return inside_launch_curtain(world_point) || sample_launch_waterline(world_point, 0.0).clipped;
}
