#ifndef WATCHER_OFFSHORE_RISE_SURFACE
#define WATCHER_OFFSHORE_RISE_SURFACE

// Keep constants and formulas aligned with architecture/Watcher.Domain/Voyage/OffshoreRiseField.cs.
uniform float offshore_rise_m = 0.0;
uniform sampler2D voyage_rise_zones : filter_nearest, repeat_disable;
uniform int voyage_rise_zone_count = 0;
uniform vec2 voyage_rise_profile = vec2(90.0, 12.6);

vec3 voyage_offshore_rise_distance(vec2 chart_xz, float reach, float join_m) {
	vec3 best = vec3(reach + 2.0 * join_m, 0.0, 0.0);
	for (int i = 0; i < voyage_rise_zone_count; i++) {
		vec4 pose = texelFetch(voyage_rise_zones, ivec2(i, 0), 0);
		vec4 shape = texelFetch(voyage_rise_zones, ivec2(i, 1), 0);
		vec2 delta = chart_xz - pose.xy;
		float reject = shape.w + best.x + join_m;
		if (dot(delta, delta) >= reject * reject) continue;

		vec2 local = vec2(delta.x * pose.z - delta.y * pose.w, delta.x * pose.w + delta.y * pose.z);
		vec2 outside = local - clamp(local, -shape.xy, shape.xy);
		float out_sq = dot(outside, outside);
		if (out_sq <= shape.z * shape.z) return vec3(0.0);

		float out_len = sqrt(out_sq);
		float cand_dist = out_len - shape.z;
		if (cand_dist >= best.x + join_m) continue;

		vec2 local_grad = outside / out_len;
		vec2 chart_grad = vec2(local_grad.x * pose.z + local_grad.y * pose.w,
				-local_grad.x * pose.w + local_grad.y * pose.z);
		vec3 candidate = vec3(cand_dist, chart_grad);
		if (cand_dist <= best.x - join_m) {
			best = candidate;
			continue;
		}
		float blend = clamp(0.5 + (best.x - cand_dist) / (2.0 * join_m), 0.0, 1.0);
		best = mix(best, candidate, blend) - vec3(join_m * blend * (1.0 - blend), 0.0, 0.0);
		if (best.x <= 0.0) return vec3(0.0);
	}
	return best.x >= reach ? vec3(reach, 0.0, 0.0) : best;
}

vec3 voyage_offshore_rise_surface(vec2 coast_xz) {
	if (offshore_rise_m == 0.0) return vec3(0.0);
	if (voyage_rise_zone_count <= 0) return vec3(offshore_rise_m, 0.0, 0.0);
	float width = max(voyage_rise_profile.x, 1.0);
	float join_m = max(voyage_rise_profile.y, 1.0);
	vec2 chart = ocean_hill_chart_position(coast_xz);
	vec3 edge = voyage_offshore_rise_distance(chart, width, join_m);
	if (edge.x <= 0.0) return vec3(0.0);
	if (edge.x >= width) return vec3(offshore_rise_m, 0.0, 0.0);
	float t = edge.x / width;
	float weight = ocean_hill_shore_weight(t);
	float parabola = t * (1.0 - t);
	vec2 chart_grad = edge.yz * (offshore_rise_m * 30.0 * parabola * parabola / width);
	vec2 coast_grad = vec2(dot(hill_chart_axes.xz, chart_grad), dot(hill_chart_axes.yw, chart_grad));
	return vec3(offshore_rise_m * weight, coast_grad);
}

float voyage_offshore_rise_height(vec2 coast_xz) {
	return voyage_offshore_rise_surface(coast_xz).x;
}

#endif
