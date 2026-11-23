// Four probes span at most 9 m. The overlapping 1.15 m bake footprints
// retain narrow walls and rails between successive probe positions.
const float ROUTE_CLEARANCE_M = 0.8;
float path_gap(vec3 point, vec3 offset) {
	float gap = obstacle_gap(point + offset * 0.25);
	gap = min(gap, obstacle_gap(point + offset * 0.50));
	gap = min(gap, obstacle_gap(point + offset * 0.75));
	return min(gap, obstacle_gap(point + offset));
}

vec3 clear_course(vec3 point, vec3 air, vec3 velocity, float preferred_side, out bool detour, out bool blocked) {
	float speed = length(air);
	vec3 forward = air / max(speed, 0.001);
	float reach = clamp(2.0 + speed * 0.55, 3.0, 9.0);
	detour = path_gap(point, forward * reach) < ROUTE_CLEARANCE_M;
	blocked = false;
	if (!detour) { return air; }
	vec3 side = vec3(-forward.z, 0.0, forward.x) * preferred_side;
	vec3 left = normalize(forward * 0.55 + side + vec3(0.0, 0.20, 0.0));
	if (path_gap(point, left * reach) >= ROUTE_CLEARANCE_M) { return left * speed; }
	// If a second wall blocks the turn, keep a clear tangent before reversing sides.
	vec3 tangent = velocity / max(length(velocity), 0.001);
	float alignment = dot(tangent, forward);
	if (alignment > 0.3 && alignment < 0.97 && path_gap(point, tangent * reach) >= ROUTE_CLEARANCE_M) {
		return tangent * speed;
	}
	vec3 right = normalize(forward * 0.55 - side + vec3(0.0, 0.20, 0.0));
	if (path_gap(point, right * reach) >= ROUTE_CLEARANCE_M) { return right * speed; }
	vec3 climb = normalize(forward + vec3(0.0, 0.85, 0.0));
	if (path_gap(point, climb * reach) >= ROUTE_CLEARANCE_M) { return climb * speed; }
	blocked = true;
	return vec3(0.0);
}

vec3 advance_ribbon(vec3 point, vec3 air, float side, float dt, float turn_time, inout vec3 velocity, inout float fade) {
	if (fade >= 1.0) {
		bool detour, blocked;
		vec3 course = clear_course(point, air, velocity, side, detour, blocked);
		// Limit the turning distance in a gale while retaining the slower open-air response.
		float response = detour ? min(turn_time, 1.8 / max(length(velocity), 9.0)) : turn_time;
		velocity = mix(velocity, course, 1.0 - exp(-dt / response));
		vec3 next_point = outside_tower(point + velocity * dt);
		if (!blocked && obstacle_gap(next_point) >= 0.45) { return next_point; }
	}
	fade = max(0.0, fade - dt * 3.5);
	return point;
}
