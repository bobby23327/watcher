#include "res://world/weather/ocean_surface.gdshaderinc"

uniform bool ribbon_ocean_bound = false;
uniform float ribbon_coastal_share : hint_range(0.0, 1.0) = 0.55;
const float COASTAL_MIN_WIND = 8.0;
const float COASTAL_BRUSH_MARK = 3.0;
const float CLIFF_BRUSH_MARK = 4.0;
const float SEA_CLEARANCE_M = 0.62;
const float SEA_MIN_CLEARANCE_M = 0.46;
const vec2 SEA_STANDOFF_M = vec2(1.05, 1.65);
const vec2 SEA_STROKE_LENGTH_M = vec2(12.0, 18.0);
const float WET_DEPTH_M = 0.32;
const float CLIFF_DRY_EDGE_M = 1.0;
const vec2 CLIFF_RELIEF_M = vec2(6.5, 12.0);
const float CLIFF_NEAR_M = 4.25;
const vec2 CLIFF_LOOKAHEAD_RANGE_M = vec2(8.0, 12.0);
const float CLIFF_LOOKAHEAD_SECONDS = 0.38;
const float CLIFF_BRAKING_M = 1.4;
const float CLIFF_HALF_WIDTH_M = 2.1;
const float CLIFF_RELEASE_M = 1.6;
const float COASTAL_DRIFT_SCALE = 0.76;
const float COASTAL_MAX_SPEED = 20.0;
const float LIFTOFF_PRESSURE = 0.52;
const float SEA_RESPONSE_S = 0.16;
const float WAVE_RECOVERY_S = 0.095;
const float CLIFF_RESPONSE_S = 0.11;
const float WAVE_LOOKAHEAD_S = 0.24;

// Read the same bed sounding and offshore rise as the visible sea before sampling its waves.
vec2 ribbon_water_column(vec2 point) {
	vec2 local = (coast_from_world * vec4(point.x, 0.0, point.y, 1.0)).xz;
	vec3 sounding = coastal_bed_sample(local).rgb;
	float mean = u_TideLevel + offshore_rise_m * sounding.b;
	return vec2(mix(BED_DEPTH_RANGE_M.x, BED_DEPTH_RANGE_M.y, sounding.r) + mean, mean - coast_from_world[3].y);
}

vec3 ribbon_wave_displacement(vec2 source, float blend) {
	vec3 wave = vec3(0.0);
	if (fft_sea_gains.x > 0.0) {
		float shelter = 1.0;
		vec2 uv = (source - swell_shelter_domain.xy) * swell_shelter_domain.zw;
		if (swell_shelter_domain.z > 0.0 && all(greaterThanEqual(uv, vec2(0.0))) && all(lessThanEqual(uv, vec2(1.0)))) {
			shelter = swell_transmission(uv);
		}
		wave = fft_interpolated_field(fft_tile_uv(source, FFT_DOMAIN_M.x, 0.0), blend) * (fft_sea_gains.x * shelter);
	}
	if (fft_sea_gains.y > 0.0) {
		wave += fft_interpolated_field(fft_tile_uv(source, FFT_DOMAIN_M.y, FFT_TILE_ROWS), blend) * fft_sea_gains.y;
	}
	wave = special_sea_orbit(source, wave_clock, wave + cross_sea_displacement(source));
	wave.xz *= orbital_steepness;
	return wave;
}

float ribbon_wave_blend() {
	float interval = max(fft_sea_times.y - fft_sea_times.x, 0.0001);
	return clamp((wave_clock - fft_sea_times.x) / interval, 0.0, 1.0);
}

float ribbon_swell_height(vec2 point, float blend, out vec2 best_source) {
	const int ORBIT_SAMPLES = 3;
	vec2 source = point;
	best_source = point;
	float elevation = 0.0;
	float best_error = 1e10;
	for (int sample_index = 0; sample_index < ORBIT_SAMPLES; sample_index++) {
		vec3 wave = ribbon_wave_displacement(source, blend);
		vec2 residual = source + wave.xz - point;
		float error = dot(residual, residual);
		if (error < best_error) {
			best_error = error;
			best_source = source;
			elevation = wave.y;
		}
		if (error < 0.0025) { break; }
		source -= residual;
	}
	return elevation;
}

float ribbon_sea_height(vec2 point, float mean) {
	vec2 source;
	vec2 local = (coast_from_world * vec4(point.x, 0.0, point.y, 1.0)).xz;
	float incident = mean + coast_from_world[3].y + ribbon_swell_height(local, ribbon_wave_blend(), source)
			+ particle_wave_surface(local, wave_clock).x;
	return shore_backwash_height(local, incident) - coast_from_world[3].y;
}

bool coastal_birth(vec3 eye, float stand_off, inout vec3 point) {
	vec2 column = ribbon_water_column(point.xz);
	if (column.x < WET_DEPTH_M || abs(eye.y - column.y) > ribbon_range.y + 4.0) { return false; }
	point.y = ribbon_sea_height(point.xz, column.y) + stand_off;
	float radius = distance(eye, point);
	return radius > ribbon_range.x && radius < ribbon_range.y
		&& clear_tower_birth(point) && coastal_obstacle_gap(point) > ROUTE_CLEARANCE_M;
}

float cliff_top(vec3 point) {
	vec3 local = (world_to_coast * vec4(point, 1.0)).xyz;
	return point.y - flow_gap_local(local);
}

float headwall_pressure(vec3 probe, vec2 flank, float sea_mean) {
	float roof = cliff_top(probe);
	if (roof < sea_mean + CLIFF_RELIEF_M.x || roof < probe.y - CLIFF_RELEASE_M) { return 0.0; }
	if (ribbon_water_column(probe.xz).x > CLIFF_DRY_EDGE_M) { return 0.0; }
	vec3 edge = vec3(flank.x, 0.0, flank.y) * CLIFF_HALF_WIDTH_M;
	float shoulders = min(cliff_top(probe + edge), cliff_top(probe - edge));
	float breadth = smoothstep(CLIFF_RELIEF_M.x - 1.5, CLIFF_RELIEF_M.y - 2.0, shoulders - sea_mean);
	return breadth * smoothstep(-CLIFF_RELEASE_M, 2.0, roof - probe.y);
}

vec2 cliff_lift_at(vec3 point, vec2 forward, vec2 flank, float speed, float mean) {
	if (inverse_map_span <= 0.0) { return vec2(0.0); }
	vec3 heading = vec3(forward.x, 0.0, forward.y);
	float reach = clamp(speed * CLIFF_LOOKAHEAD_SECONDS + CLIFF_NEAR_M,
		CLIFF_LOOKAHEAD_RANGE_M.x, CLIFF_LOOKAHEAD_RANGE_M.y);
	float near_pressure = headwall_pressure(point + heading * CLIFF_NEAR_M, flank, mean);
	float middle_pressure = headwall_pressure(point + heading * (reach * 0.65), flank, mean);
	float far_pressure = headwall_pressure(point + heading * reach, flank, mean);
	float lift = max(near_pressure, max(middle_pressure * 0.83, far_pressure * 0.57));
	float brake = max(near_pressure, max(middle_pressure * 0.68, far_pressure * 0.22));
	if (lift > 0.0) {
		float roof = cliff_top(point + heading * CLIFF_BRAKING_M);
		float nudge = 1.0 - smoothstep(GEOMETRY_CLEARANCE_M, CLIFF_RELEASE_M, point.y - roof);
		brake = max(brake, nudge * smoothstep(0.0, 0.08, lift));
	}
	return vec2(lift, brake);
}

vec3 coastal_advection(vec3 air) {
	return air * min(COASTAL_DRIFT_SCALE, COASTAL_MAX_SPEED / max(length(air), WIND_EPSILON));
}

vec3 limit_coastal_speed(vec3 motion) {
	return motion * min(1.0, COASTAL_MAX_SPEED / max(length(motion), WIND_EPSILON));
}

vec3 coastal_course(vec3 air, vec2 cliff, vec2 flank, float sea_rise, float speed, float eddy) {
	vec3 course = air;
	course.xz = air.xz * (1.0 - 0.94 * cliff.y) + flank * (speed * cliff.x * eddy);
	course.y = mix(sea_rise, 1.14 * speed, cliff.x);
	return limit_coastal_speed(course);
}

vec2 wave_following_rise(vec3 point, vec2 ahead, vec2 forward, float mean, float stand_off, float speed) {
	float blend = ribbon_wave_blend();
	vec2 source;
	ahead = (coast_from_world * vec4(ahead.x, 0.0, ahead.y, 1.0)).xz;
	forward = (mat3(coast_from_world) * vec3(forward.x, 0.0, forward.y)).xz;
	float swell = ribbon_swell_height(ahead, blend, source);
	float packet = particle_wave_surface(ahead, wave_clock).x;
	float wave = mean + swell + packet;
	// A rising windward wave face needs a gradual response before the swept clearance limit.
	vec2 lead = forward * (speed * WAVE_LOOKAHEAD_S);
	float next_swell = ribbon_wave_displacement(source + lead, blend).y;
	float next_packet = particle_wave_surface(ahead + lead, wave_clock).x;
	float rising = max(next_swell + next_packet - swell - packet, 0.0) / WAVE_LOOKAHEAD_S;
	float response = clamp((wave + stand_off - point.y) * 5.2 + rising, -speed * 0.56, speed * 0.96);
	return vec2(response, wave);
}

float coastal_turn_response(float gap, float stand_off, float relax, float brake) {
	float pressure = relax * (1.0 - smoothstep(SEA_CLEARANCE_M, stand_off + 0.25, gap));
	return mix(mix(SEA_RESPONSE_S, WAVE_RECOVERY_S, pressure), CLIFF_RESPONSE_S, brake);
}

vec3 keep_wave_clearance(vec3 draft, vec3 velocity, float rise, float side, float dt) {
	if (dt <= 0.0 || draft.y * dt >= rise) { return draft; }
	vec3 lift = vec3(draft.x, rise / dt, draft.z);
	return turn_ribbon_velocity(velocity, limit_coastal_speed(lift), side, dt, 1.0);
}

vec3 advance_coastal_ribbon(vec3 point, vec3 air, float seconds, float dt, float stand_off, float turn_time,
		inout vec3 velocity, inout vec4 custom) {
	vec3 drift = coastal_advection(air);
	float speed = length(drift.xz);
	float side = sign(custom.w);
	vec2 forward = drift.xz / max(speed, WIND_EPSILON);
	vec2 flank = vec2(-forward.y, forward.x);
	vec2 ahead = point.xz + velocity.xz * dt;
	vec2 column = ribbon_water_column(ahead);
	vec2 cliff = cliff_lift_at(point, forward, flank, speed, column.y);
	bool climbing = abs(custom.w) == CLIFF_BRUSH_MARK;
	if (cliff.x >= LIFTOFF_PRESSURE) {
		custom.w = side * CLIFF_BRUSH_MARK;
		climbing = true;
	} else if (cliff.x < 0.025 && (climbing || column.x <= WET_DEPTH_M || speed <= WIND_EPSILON)) {
		custom.w = side * STRAIGHT_BRUSH_MARK;
		return advance_ribbon(point, air * ribbon_motion_scale, side, dt, turn_time, velocity, custom.z);
	}
	float relax = climbing ? 0.0 : 1.0 - smoothstep(0.10, LIFTOFF_PRESSURE, cliff.x);
	vec2 wave = relax > 0.0 ? wave_following_rise(point, ahead, forward, column.y, stand_off, speed) : vec2(0.0);
	float sea_rise = mix(drift.y, wave.x, relax);
	float eddy = side * 0.12 + sin(point.y * 0.52 - seconds * 1.14) * 0.10;
	vec3 course = coastal_course(drift, cliff, flank, sea_rise, speed, eddy);
	float response = coastal_turn_response(point.y - wave.y, stand_off, relax, cliff.y);
	vec3 draft = turn_ribbon_velocity(velocity, course, side, dt, 1.0 - exp(-dt / response));
	if (relax > 0.0) { draft = keep_wave_clearance(draft, velocity, wave.y + SEA_CLEARANCE_M - point.y, side, dt); }
	float floor_y = relax > 0.0 ? wave.y + SEA_MIN_CLEARANCE_M : OPEN_AIR_FLOOR_M;
	return sweep_ribbon_step(point, course, draft, side, dt, true, floor_y, velocity, custom.z);
}
