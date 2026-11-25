uniform vec2 ribbon_range = vec2(8.0, 32.0);
uniform sampler2D obstacle_heights : repeat_disable, filter_nearest;
uniform mat4 world_to_coast;
uniform float inverse_map_span = 0.0;

float ribbon_shell_opacity(float eye_distance) {
	float feather = min(2.0, (ribbon_range.y - ribbon_range.x) * 0.25);
	return smoothstep(ribbon_range.x, ribbon_range.x + feather, eye_distance)
		* (1.0 - smoothstep(ribbon_range.y - feather, ribbon_range.y, eye_distance));
}

float coastal_elevation(vec3 point) {
	return inverse_map_span > 0.0 ? (world_to_coast * vec4(point, 1.0)).y : point.y;
}

float obstacle_gap(vec3 point) {
	if (inverse_map_span == 0.0) { return point.y; }
	vec3 local = (world_to_coast * vec4(point, 1.0)).xyz;
	vec2 uv = local.xz * inverse_map_span + 0.5;
	if (any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) { return local.y; }
	return local.y - textureLod(obstacle_heights, uv, 0.0).r;
}

float coastal_obstacle_gap(vec3 point) {
	const float EMPTY_COLUMN_M = 0.01;
	const float OPEN_AIR_M = 100.0;
	if (inverse_map_span <= 0.0) { return OPEN_AIR_M; }
	vec3 local = (world_to_coast * vec4(point, 1.0)).xyz;
	vec2 uv = local.xz * inverse_map_span + 0.5;
	if (any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) { return OPEN_AIR_M; }
	float roof = textureLod(obstacle_heights, uv, 0.0).r;
	// Zero marks an unsurveyed water column, including troughs below the bake floor.
	return roof > EMPTY_COLUMN_M ? local.y - roof : OPEN_AIR_M;
}
