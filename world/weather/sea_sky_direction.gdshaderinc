vec3 sea_sky_direction(vec2 uv) {
	vec2 square = 2.0 * uv - 1.0;
	vec2 xz = 0.5 * vec2(square.x + square.y, square.x - square.y);
	return normalize(vec3(xz.x, 1.0 - abs(xz.x) - abs(xz.y), xz.y));
}

vec2 sea_sky_coordinates(vec3 ray) {
	vec2 p = ray.xz / (abs(ray.x) + max(ray.y, 0.0) + abs(ray.z));
	return 0.5 + 0.5 * vec2(p.x + p.y, p.x - p.y);
}
