const float KM_PER_METRE = 0.001;
const float DETAIL_WIND_EXCESS = 0.46;
const float DETAIL_UPDRAFT_RATIO = 0.16;
const float CLOUD_TOP_LEAN_KM = 0.58;
const vec3 EROSION_FREQUENCY_PER_KM = vec3(0.53, 0.64, 0.57);
const float EROSION_DENSITY = 0.13;

vec2 cloud_shell_roots(vec3 eye_km, vec3 ray, float shell_height) {
	float along = (EARTH_RADIUS_KM + eye_km.y) * ray.y + dot(eye_km.xz, ray.xz);
	float radial = (eye_km.y - shell_height) * (2.0 * EARTH_RADIUS_KM + eye_km.y + shell_height)
			+ dot(eye_km.xz, eye_km.xz);
	float discriminant = along * along - radial;
	if (discriminant < 0.0) { return vec2(CLOUD_RANGE_KM, -CLOUD_RANGE_KM); }
	// The second root uses the product of the roots to retain precision for vertical rays.
	float far_root = -along - (along >= 0.0 ? 1.0 : -1.0) * sqrt(discriminant);
	if (far_root == 0.0) { return vec2(0.0); }
	float near_root = radial / far_root;
	return vec2(min(near_root, far_root), max(near_root, far_root));
}

vec2 cloud_ray_segment(vec3 eye_km, vec3 ray, vec2 heights) {
	vec2 outer = cloud_shell_roots(eye_km, ray, heights.y);
	vec2 segment = vec2(max(0.0, outer.x), min(CLOUD_RANGE_KM, outer.y));
	// The mirrored observer sits under the sea and must see the same open sky.
	if (eye_km.y >= 0.0 && ray.y < 0.0) {
		vec2 sea = cloud_shell_roots(eye_km, ray, 0.0);
		if (sea.x >= 0.0 && sea.x <= sea.y) { segment.y = min(segment.y, sea.x); }
	}
	vec2 inner = cloud_shell_roots(eye_km, ray, heights.x);
	if (inner.x < inner.y && inner.y > segment.x) {
		if (inner.x <= segment.x) {
			segment.x = inner.y;
		} else if (inner.y >= segment.y) {
			segment.y = min(segment.y, inner.x);
		}
	}
	return segment;
}

vec2 cloud_step_interval(int index, int count, float span, float stretch) {
	// Long grazing rays still need small steps near the eye to resolve the nearest cloud edges.
	vec2 fraction = vec2(float(index), float(index + 1)) / float(count);
	return span * mix(fraction, fraction * fraction, stretch);
}

vec3 cloud_sample_position(vec3 eye_km, vec3 ray, float distance_km, vec2 drift_km) {
	vec3 point = eye_km + distance_km * ray;
	// Use height above the curved sea surface, also for long, nearly horizontal rays.
	float radius = EARTH_RADIUS_KM + point.y;
	float lateral_sq = dot(point.xz, point.xz);
	point.y += lateral_sq / (sqrt(radius * radius + lateral_sq) + radius);
	point.xz -= drift_km;
	return point;
}

vec3 wind_sheared_shape(vec3 point, float height) {
	point.xz -= normalize(WIND_KM_PER_SECOND) * CLOUD_TOP_LEAN_KM * clamp(height, 0.0, 1.0);
	return point;
}

float erode_cloud_edge(vec3 advected_point, vec2 drift_km, float density) {
	if (density <= 0.0) { return 0.0; }
	// Independent advection lets the edges roll without stretching the bank over long sessions.
	vec3 slip = vec3(drift_km.x * DETAIL_WIND_EXCESS, length(drift_km) * DETAIL_UPDRAFT_RATIO,
			drift_km.y * DETAIL_WIND_EXCESS);
	float detail = textureLod(billows, (advected_point - slip) * EROSION_FREQUENCY_PER_KM, 0.0).r;
	return max(0.0, density - EROSION_DENSITY * (1.0 - detail));
}
