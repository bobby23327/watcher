const float ROUTE_CLEARANCE_M = 0.8;
const float GEOMETRY_CLEARANCE_M = 0.45;
const float MAX_SWEEP_INTERVAL_M = 0.35;
const float WIND_EPSILON = 0.001;
const float PRESSURE_BAND_M = 0.6;
const float BASE_LOOKAHEAD_M = 2.75;
const float MIN_LOOKAHEAD_M = 2.5;
const float MAX_LOOKAHEAD_M = 10.0;
const float LOOKAHEAD_SECONDS = 0.35;
const float NEAR_PRESSURE_FRACTION = 0.38;
const float FAR_PRESSURE_WEIGHT = 0.86;
const float SHOULDER_FORWARD_FRACTION = 0.60;
const float SHOULDER_SIDE_FRACTION = 0.58;
const float OPEN_FLANK_WEIGHT = 1.60;
const float PREFERRED_FLANK_WEIGHT = 0.72;
const float WALL_FORWARD_SHARE = 0.17;
const float WALL_FLANK_SHARE = 1.40;
const float OPEN_FLANK_LIFT = 0.12;
const float ENCLOSED_LIFT = 1.10;
const float TURN_DISTANCE_M = 1.5;
const float TURN_REFERENCE_SPEED = 9.0;
const float CONTACT_TANGENT_SHARE = 0.34;
const float CONTACT_OUTWARD_SHARE = 0.20;
const float SHELTERED_FADE_RATE = 3.5;
const float MAX_TURN_PER_STEP = 0.28;
const float OPEN_AIR_FLOOR_M = -10000.0;

// Bilinear pressure steers smoothly, but only the nearest baked columns set clearance.
uniform sampler2D ribbon_flow_heights : repeat_disable, filter_linear;
uniform float ribbon_min_turn_radius_m : hint_range(1.0, 12.0, 0.1) = 4.0;

float flow_gap_local(vec3 point) {
	vec2 uv = point.xz * inverse_map_span + 0.5;
	if (inverse_map_span <= 0.0 || any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) {
		return point.y;
	}
	return point.y - textureLod(ribbon_flow_heights, uv, 0.0).r;
}

float wind_pressure(vec3 point) {
	float gap = flow_gap_local(point);
	return 1.0 - smoothstep(GEOMETRY_CLEARANCE_M, ROUTE_CLEARANCE_M + PRESSURE_BAND_M, gap);
}

vec3 wind_flank(vec3 direction) {
	float horizontal_speed = length(direction.xz);
	return horizontal_speed > WIND_EPSILON
		? vec3(-direction.z, 0.0, direction.x) / horizontal_speed
		: vec3(0.0, 0.0, 1.0);
}

vec3 steered_wind(vec3 point, vec3 air, float preferred_side, out float pressure) {
	pressure = 0.0;
	float speed = length(air);
	if (inverse_map_span <= 0.0 || speed <= WIND_EPSILON) { return air; }
	vec3 forward = air / speed;
	vec3 flank = wind_flank(forward);
	vec3 local = (world_to_coast * vec4(point, 1.0)).xyz;
	mat3 to_coast = mat3(world_to_coast);
	float reach = clamp(BASE_LOOKAHEAD_M + speed * LOOKAHEAD_SECONDS, MIN_LOOKAHEAD_M, MAX_LOOKAHEAD_M);
	vec3 ahead = (to_coast * forward) * reach;
	pressure = max(wind_pressure(local + ahead * NEAR_PRESSURE_FRACTION), FAR_PRESSURE_WEIGHT * wind_pressure(local + ahead));
	if (pressure <= 0.0) { return air; }
	vec3 shoulders = (to_coast * flank) * (SHOULDER_SIDE_FRACTION * reach);
	vec3 near_wall = local + ahead * SHOULDER_FORWARD_FRACTION;
	float positive_side = wind_pressure(near_wall + shoulders);
	float negative_side = wind_pressure(near_wall - shoulders);
	// Give head-on strokes a stable side while allowing a filled shoulder to override it.
	float lateral = clamp(OPEN_FLANK_WEIGHT * (negative_side - positive_side) + PREFERRED_FLANK_WEIGHT * preferred_side, -1.0, 1.0);
	float lift = mix(OPEN_FLANK_LIFT, ENCLOSED_LIFT, min(positive_side, negative_side));
	vec3 tangent_wind = forward * WALL_FORWARD_SHARE + flank * (WALL_FLANK_SHARE * lateral) + vec3(0.0, lift, 0.0);
	float tangent_length = length(tangent_wind);
	vec3 tangent = tangent_length > WIND_EPSILON ? tangent_wind / tangent_length : vec3(0.0, 1.0, 0.0);
	return mix(air, tangent * speed, pressure);
}

vec3 obstacle_normal(vec3 point) {
	vec3 local = (world_to_coast * vec4(point, 1.0)).xyz;
	const float STEP_M = 0.65;
	vec3 x = vec3(STEP_M, 0.0, 0.0);
	vec3 z = vec3(0.0, 0.0, STEP_M);
	vec3 gradient = vec3(flow_gap_local(local + x) - flow_gap_local(local - x), 2.0 * STEP_M,
		flow_gap_local(local + z) - flow_gap_local(local - z));
	return normalize(transpose(mat3(world_to_coast)) * gradient);
}

bool ribbon_sweep(vec3 from, vec3 to, bool coast, out vec3 contact) {
	vec3 motion = to - from;
	// Keep the march interval under one baked column to catch thin obstacles between frames.
	int steps = int(ceil(length(motion) / MAX_SWEEP_INTERVAL_M));
	for (int step = 1; step <= steps; step++) {
		contact = from + motion * (float(step) / float(steps));
		float gap = coast ? coastal_obstacle_gap(contact) : obstacle_gap(contact);
		float tower_gap = distance(contact.xz, tower_base_radius.xz) - cylinder_radius(contact.y);
		if (gap < GEOMETRY_CLEARANCE_M || tower_gap < 0.0) { return false; }
	}
	contact = to;
	return true;
}

vec3 contact_wind(vec3 contact, vec3 air, vec3 velocity, float side) {
	vec3 normal = inverse_map_span > 0.0 ? obstacle_normal(contact) : vec3(0.0, 1.0, 0.0);
	vec3 tangent = velocity - normal * min(dot(velocity, normal), 0.0);
	vec3 flank = wind_flank(air) * side;
	flank -= normal * dot(flank, normal);
	float speed = length(air);
	return tangent + speed * (CONTACT_TANGENT_SHARE * flank + CONTACT_OUTWARD_SHARE * normal);
}

vec3 turn_ribbon_velocity(vec3 previous, vec3 target, float side, float dt, float weight) {
	float before = length(previous), after = length(target);
	if (before < WIND_EPSILON) { return target * weight; }
	if (after < WIND_EPSILON) { return previous * (1.0 - weight); }
	float speed = mix(before, after, weight);
	vec3 forward = previous / before;
	vec3 direction = target / after;
	float alignment = clamp(dot(forward, direction), -1.0, 1.0);
	vec3 lateral = direction - forward * alignment;
	float sine = length(lateral);
	if (sine <= WIND_EPSILON && alignment > 0.0) { return forward * speed; }
	lateral = sine > WIND_EPSILON ? lateral / sine : wind_flank(forward) * side;
	// Using the shorter segment also bounds the turn when the particle brakes.
	float limit = min(MAX_TURN_PER_STEP, min(before, speed) * dt / ribbon_min_turn_radius_m);
	float angle = min(atan(sine, alignment) * weight, limit);
	return (forward * cos(angle) + lateral * sin(angle)) * speed;
}

vec3 sweep_ribbon_step(vec3 point, vec3 air, vec3 draft, float side, float dt, bool coast, float floor_y,
		inout vec3 velocity, inout float fade) {
	if (fade < 1.0) {
		fade = max(0.0, fade - dt * SHELTERED_FADE_RATE);
		return point;
	}
	vec3 contact;
	vec3 next_point = point + draft * dt;
	if (!ribbon_sweep(point, next_point, coast, contact)) {
		vec3 tangent = contact_wind(contact, air, draft, side);
		tangent *= min(1.0, length(draft) / max(length(tangent), WIND_EPSILON));
		draft = turn_ribbon_velocity(velocity, tangent, side, dt, 1.0);
		next_point = point + draft * dt;
		if (!ribbon_sweep(point, next_point, coast, contact)) {
			fade = max(0.0, fade - dt * SHELTERED_FADE_RATE);
			return point;
		}
	}
	if (next_point.y < floor_y) {
		fade = max(0.0, fade - dt * SHELTERED_FADE_RATE);
		return point;
	}
	velocity = draft;
	return next_point;
}

vec3 advance_ribbon(vec3 point, vec3 air, float side, float dt, float turn_time, inout vec3 velocity, inout float fade) {
	float pressure;
	vec3 course = steered_wind(point, air, side, pressure);
	float boundary_response = min(turn_time, TURN_DISTANCE_M / max(length(velocity), TURN_REFERENCE_SPEED));
	float response = mix(turn_time, boundary_response, pressure);
	vec3 draft = turn_ribbon_velocity(velocity, course, side, dt, 1.0 - exp(-dt / response));
	return sweep_ribbon_step(point, air, draft, side, dt, false, OPEN_AIR_FLOOR_M, velocity, fade);
}
