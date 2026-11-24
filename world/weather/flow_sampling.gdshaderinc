// Each sample has zero weight when its coordinates wrap back upstream.
vec4 sample_flowing_detail(sampler2D detail, vec2 uv, vec2 travel_per_cycle, float cycles) {
	vec2 phase = fract(vec2(cycles) + vec2(0.0, 0.5));
	vec4 first = texture(detail, uv - phase.x * travel_per_cycle);
	vec4 second = texture(detail, uv - phase.y * travel_per_cycle + vec2(0.37, 0.61));
	return mix(second, first, 1.0 - abs(2.0 * phase.x - 1.0));
}
