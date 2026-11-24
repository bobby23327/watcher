instance uniform float wind_travel : hint_range(0.0, 0.65, 0.01) = 0.0;
instance uniform vec2 wind_heading = vec2(0.809, -0.588);
instance uniform float wind_speed_mps = 0.0;

const float FRONT_WINDOW_SECONDS = 5.8;

// The same integer sequence drives patrol, ropes and foliage across a travelling front.
uint front_bits(int window_id) {
	uint state = uint(window_id) * 747796405u + 2891336453u;
	uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
	return (word >> 22u) ^ word;
}

float front_draw(uint bits, uint shift) {
	return float((bits >> shift) & 255u) / 255.0;
}

float front_start(int window_id, uint bits) {
	return (float(window_id) + 0.82 * front_draw(bits, 0u)) * FRONT_WINDOW_SECONDS;
}

float coastal_gust(vec3 world_point, float seconds) {
	float energy = smoothstep(0.0, 28.0, wind_speed_mps);
	float t = seconds - dot(world_point.xz, wind_heading) / mix(8.0, 26.0, energy);
	int n = int(floor(t / FRONT_WINDOW_SECONDS));
	uint bits = front_bits(n);
	float start = front_start(n, bits);
	float end;
	if (t < start) {
		end = start;
		n -= 1;
		bits = front_bits(n);
		start = front_start(n, bits);
	} else {
		end = front_start(n + 1, front_bits(n + 1));
	}
	float chance = mix(0.28, 0.98, energy), threshold = front_draw(bits, 24u);
	float active = smoothstep(threshold - 0.05, threshold + 0.05, chance);
	float width = mix(0.20 + 0.13 * energy, 0.48 + 0.32 * energy, front_draw(bits, 8u));
	float peak_draw = front_draw(bits, 16u);
	float peak = mix(0.14 + 0.22 * energy, 0.52 + 0.48 * energy, peak_draw);
	float age = (t - start) / ((end - start) * width);
	return active * peak * smoothstep(0.0, 0.18 + 0.16 * peak_draw, age) * (1.0 - smoothstep(0.5, 1.0, age));
}
