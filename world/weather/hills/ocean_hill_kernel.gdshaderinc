const float OCEAN_HILL_DOMAIN = 2048.0;
const float OCEAN_HILL_CREST_DATUM_M = 8.0;
const vec2 OCEAN_HILL_WARP_K = 6.283185307179586 / OCEAN_HILL_DOMAIN * vec2(11.0, 7.0);

// Two area-preserving shears give the chart a smooth deformation and a closed-form gradient.
vec2 ocean_hill_warp_offset(vec2 wrapped, vec3 warp, out vec2 shear) {
	float a = OCEAN_HILL_WARP_K.x * wrapped.y + warp.y;
	float dx = warp.x * sin(a);
	float b = OCEAN_HILL_WARP_K.y * (wrapped.x + dx) + warp.z;
	shear = warp.x * OCEAN_HILL_WARP_K * vec2(cos(a), 0.72 * cos(b));
	return vec2(dx, 0.72 * warp.x * sin(b));
}

vec3 ocean_hill_kernel(vec2 delta, vec2 inverse_radius, vec4 shape) {
	vec2 across = vec2(-shape.y, shape.x);
	vec2 uv = inverse_radius * vec2(dot(shape.xy, delta), dot(across, delta));
	float rr = dot(uv, uv);
	if (rr >= 1.0) return vec3(0.0);
	float width = 1.2 * (3.0 - shape.w);
	float edge = 1.0 - rr;
	float body = 1.0 + width * rr;
	float weight = shape.z * edge * edge;
	float slope = 2.0 * weight * (width * edge - 3.0 * body);
	vec2 grad = slope * (shape.xy * (uv.x * inverse_radius.x) + across * (uv.y * inverse_radius.y));
	return vec3(weight * edge * body, grad);
}

vec3 ocean_hill_warp_gradient(vec3 field, vec2 shear) {
	field.y += shear.y * field.z;
	field.z += shear.x * field.y;
	return field;
}
