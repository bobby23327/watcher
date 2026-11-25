uniform vec2 air_velocity = vec2(0.0);
uniform vec4 tower_base_radius = vec4(0.0);
uniform float tower_height = 18.0;
uniform float curl_strength : hint_range(0.0, 2.0) = 1.0;

// Curl of a smooth three-component periodic noise potential. The two transverse
// components make the wake roll around the direction of travel.
vec3 curl_eddy(vec3 p) {
	return vec3(cos(p.y + 0.6 * p.z), cos(p.z + 0.8 * p.x), cos(p.x + 0.7 * p.y));
}

float cylinder_radius(float y) {
	float height = y - tower_base_radius.y;
	return tower_base_radius.w * smoothstep(-2.0, 0.0, height)
		* (1.0 - smoothstep(tower_height - 1.0, tower_height + 1.0, height));
}

vec2 shed_vortex(vec2 local, float side, float phase, float radius) {
	float travel = fract(phase);
	vec2 center = vec2(1.45 + 3.8 * travel, side * 0.65) * radius;
	vec2 offset = (local - center) / radius;
	float envelope = sin(PI * travel) * exp(-1.25 * dot(offset, offset));
	return side * vec2(-offset.y, offset.x) * envelope * 2.8;
}

vec3 airflow_for_wind(vec3 point, float seconds, vec2 wind) {
	float speed = length(wind);
	vec2 along = wind / max(speed, 0.001);
	vec2 across = vec2(-along.y, along.x);
	vec3 moving = point * 0.17 - vec3(wind.x, 0.0, wind.y) * seconds * 0.045;
	vec3 eddy = 0.105 * curl_eddy(moving) + 0.025 * curl_eddy(2.17 * moving + 3.1);
	float roll = dot(moving.xz, along);
	eddy.xz += across * (0.15 * cos(roll));
	eddy.y += 0.15 * sin(roll);
	eddy *= curl_strength;
	vec2 flow = along + eddy.xz;
	float radius = cylinder_radius(point.y);
	vec2 delta = point.xz - tower_base_radius.xz;
	if (radius > 0.01 && dot(delta, delta) < 64.0 * radius * radius) {
		vec2 normal = delta / max(length(delta), 0.001);
		float blockage = min(1.0, radius * radius / max(dot(delta, delta), 0.001));
		vec2 local = vec2(dot(delta, along), dot(delta, across));
		float phase = seconds * speed / (radius * 8.0);
		vec2 wake = shed_vortex(local, 1.0, phase, radius) + shed_vortex(local, -1.0, phase + 0.5, radius);
		flow += along * wake.x + across * wake.y;
		flow += blockage * (flow - 2.0 * dot(flow, normal) * normal);
	}
	return vec3(flow.x, eddy.y, flow.y) * speed;
}

vec3 local_airflow(vec3 point, float seconds) {
	return airflow_for_wind(point, seconds, air_velocity);
}

vec3 outside_tower(vec3 point) {
	float radius = cylinder_radius(point.y);
	vec2 offset = point.xz - tower_base_radius.xz;
	float distance_m = length(offset);
	if (distance_m < radius) {
		vec2 normal = distance_m > 0.001 ? offset / distance_m : vec2(1.0, 0.0);
		point.xz = tower_base_radius.xz + normal * radius;
	}
	return point;
}
