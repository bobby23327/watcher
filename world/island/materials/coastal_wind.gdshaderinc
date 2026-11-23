instance uniform float wind_travel : hint_range(0.0, 0.65, 0.01) = 0.0;
instance uniform vec2 wind_heading = vec2(0.809, -0.588);

float coastal_gust(vec3 world_point, float seconds) {
	float phase = -0.37 * dot(world_point.xz, wind_heading);
	float swell = sin(seconds * 1.72 + phase);
	float flutter = sin(seconds * 3.17 + phase * 1.61 + world_point.y * 0.22);
	return 0.74 * swell + 0.26 * flutter;
}
