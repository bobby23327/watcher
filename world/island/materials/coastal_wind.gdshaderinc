instance uniform float wind_travel : hint_range(0.0, 0.65, 0.01) = 0.0;

float coastal_gust(vec3 world_point, float seconds) {
	float phase = dot(world_point.xz, vec2(-0.34, 0.16));
	float swell = sin(seconds * 1.72 + phase);
	float flutter = sin(seconds * 3.17 + phase * 1.61 + world_point.y * 0.22);
	return 0.74 * swell + 0.26 * flutter;
}
