const float PARALLEL_EPSILON = 0.000001;
const vec2 OFFSHORE_HANDOFF_M = vec2(100.0, 240.0);

vec2 clip_cone_wall(vec2 interval, float a, float b, float c, float axial_step) {
	if (abs(a) <= PARALLEL_EPSILON) {
		if (abs(b) <= PARALLEL_EPSILON) { return c > 0.0 ? vec2(0.0) : interval; }
		float crossing = -c / (2.0*b);
		if (b < 0.0) { interval.x = max(interval.x, crossing); }
		else { interval.y = min(interval.y, crossing); }
		return interval;
	}
	float discriminant = b*b - a*c;
	if (discriminant < 0.0) { return a > 0.0 ? vec2(0.0) : interval; }
	// Near a grazing edge the usual subtraction loses the smaller root.
	float q = -b - (b >= 0.0 ? sqrt(discriminant) : -sqrt(discriminant));
	vec2 roots = abs(q) > PARALLEL_EPSILON ? vec2(q/a, c/q) : vec2(-b/a);
	float lo = min(roots.x, roots.y), hi = max(roots.x, roots.y);
	if (a > 0.0) { return vec2(max(interval.x, lo), min(interval.y, hi)); }
	if (axial_step > 0.0) { interval.x = max(interval.x, hi); }
	else { interval.y = min(interval.y, lo); }
	return interval;
}

vec2 beam_interval(vec3 origin, vec3 ray, vec3 axis, vec3 shape, float visible_length) {
	float z = dot(origin, axis), dz = dot(ray, axis);
	vec2 bounds = vec2(0.0, visible_length);
	if (abs(dz) > PARALLEL_EPSILON) {
		vec2 planes = (vec2(0.0, shape.z) - z) / dz;
		bounds = vec2(max(bounds.x, min(planes.x, planes.y)), min(bounds.y, max(planes.x, planes.y)));
	} else if (z < 0.0 || z > shape.z) {
		return vec2(0.0);
	}
	float slope = (shape.y - shape.x) / shape.z;
	vec3 radial = origin - z*axis, lateral_step = ray - dz*axis;
	float radius = shape.x + slope*z, growth = slope*dz;
	return clip_cone_wall(bounds, dot(lateral_step,lateral_step) - growth*growth,
		dot(radial,lateral_step) - radius*growth, dot(radial,radial) - radius*radius, dz);
}
