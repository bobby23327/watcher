instance uniform vec4 launch_wet_port : instance_index(0) = vec4(-1.3);
instance uniform vec4 launch_wet_starboard : instance_index(1) = vec4(-1.3);
instance uniform vec4 launch_wet_weather : instance_index(2) = vec4(0.0);

const vec4 LAUNCH_WET_STATIONS = vec4(-3.5, -1.6, 0.45, 3.25);

float launch_wet_height(vec4 stations, float z) {
	if (z < LAUNCH_WET_STATIONS.y) {
		return mix(stations.x, stations.y, clamp((z - LAUNCH_WET_STATIONS.x) / (LAUNCH_WET_STATIONS.y - LAUNCH_WET_STATIONS.x), 0.0, 1.0));
	}
	if (z < LAUNCH_WET_STATIONS.z) {
		return mix(stations.y, stations.z, (z - LAUNCH_WET_STATIONS.y) / (LAUNCH_WET_STATIONS.z - LAUNCH_WET_STATIONS.y));
	}
	return mix(stations.z, stations.w, clamp((z - LAUNCH_WET_STATIONS.z) / (LAUNCH_WET_STATIONS.w - LAUNCH_WET_STATIONS.z), 0.0, 1.0));
}

float launch_wet_contact(vec3 point) {
	vec4 line = mix(launch_wet_port, launch_wet_starboard, smoothstep(-0.23, 0.23, point.x));
	return 1.0 - smoothstep(-0.055, 0.085, point.y - launch_wet_height(line, point.z));
}

vec2 launch_wet_drip(vec3 point, float wet) {
	float across = point.z * 105.0 + point.x * 36.0;
	float along = point.y * 12.0 + launch_wet_weather.y * 2.1;
	float threads = pow(0.5 + 0.5 * sin(across + 0.35 * sin(along * 0.3)), 12.0);
	float resolved = 1.0 - smoothstep(0.32, 1.2, fwidth(across));
	return vec2(sin(across) * threads, cos(along - across * 0.123) * threads) * wet * resolved;
}
