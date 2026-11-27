#include "res://world/weather/launch_stations.gdshaderinc"

uniform sampler2D launch_deck_flood : filter_linear, repeat_disable;
uniform vec4 launch_deck_domain = vec4(0.0);

const float LAUNCH_DECK_CONNECTED = 0.5;

vec3 launch_deck_water(vec2 point) {
	vec2 uv = (point - launch_deck_domain.xy) * launch_deck_domain.zw;
	if (launch_deck_domain.z <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return vec3(0.0);
	vec2 size = vec2(textureSize(launch_deck_flood, 0));
	return textureLod(launch_deck_flood, (uv * (size - 1.0) + 0.5) / size, 0.0).rgb;
}

float launch_deck_floor(float z, float sheer) {
	return z <= LAUNCH_FOREDECK_END ? sheer - LAUNCH_FOREDECK_EDGE_DEPTH : LAUNCH_COCKPIT_SOLE;
}

float launch_deck_sheer(float z) {
	int aft = 1;
	while (aft < LAUNCH_STATIONS - 1 && z > LAUNCH_STATION_Z[aft]) aft++;
	float span = LAUNCH_STATION_Z[aft] - LAUNCH_STATION_Z[aft - 1];
	float t = clamp((z - LAUNCH_STATION_Z[aft - 1]) / span, 0.0, 1.0);
	return mix(LAUNCH_SECTION[aft * LAUNCH_STRAKES_PER_SIDE - 1].y,
			LAUNCH_SECTION[(aft + 1) * LAUNCH_STRAKES_PER_SIDE - 1].y, t);
}
