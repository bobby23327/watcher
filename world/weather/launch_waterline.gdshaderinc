#include "res://world/weather/launch_stations.gdshaderinc"

uniform mat4 launch_hull_from_world = mat4(0.0);

bool inside_launch(vec3 world_point) {
	if (launch_hull_from_world[3].w == 0.0) return false;
	vec3 p = (launch_hull_from_world * vec4(world_point, 1.0)).xyz;
	if (p.z <= LAUNCH_STATION_Z[0] || p.z >= LAUNCH_STATION_Z[LAUNCH_STATIONS-1] || abs(p.x) > LAUNCH_MAX_HALF_BEAM) return false;
	int aft = 1;
	while (aft < LAUNCH_STATIONS-1 && p.z > LAUNCH_STATION_Z[aft]) aft++;
	float t = (p.z - LAUNCH_STATION_Z[aft-1]) / (LAUNCH_STATION_Z[aft] - LAUNCH_STATION_Z[aft-1]);
	int fore = (aft-1) * LAUNCH_STRAKES_PER_SIDE;
	aft *= LAUNCH_STRAKES_PER_SIDE;
	vec2 lower = mix(LAUNCH_SECTION[fore], LAUNCH_SECTION[aft], t);
	if (p.y <= lower.y) return false;
	for (int i = 1; i < LAUNCH_STRAKES_PER_SIDE; i++) {
		vec2 upper = mix(LAUNCH_SECTION[fore+i], LAUNCH_SECTION[aft+i], t);
		if (p.y <= upper.y) {
			// The glTF plating splits each quad diagonally; follow that seam at this station.
			vec2 seam = p.x >= 0.0 ? mix(LAUNCH_SECTION[fore+i-1], LAUNCH_SECTION[aft+i], t)
					: mix(LAUNCH_SECTION[fore+i], LAUNCH_SECTION[aft+i-1], t);
			float half_beam = p.y <= seam.y ? mix(lower.x, seam.x, (p.y-lower.y) / max(seam.y-lower.y, 0.000001))
					: mix(seam.x, upper.x, (p.y-seam.y) / max(upper.y-seam.y, 0.000001));
			return abs(p.x) < half_beam;
		}
		lower = upper;
	}
	return abs(p.x) < lower.x;
}
