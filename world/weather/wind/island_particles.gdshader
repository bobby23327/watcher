shader_type particles;
render_mode disable_velocity, disable_force;
#include "airflow.gdshaderinc"
#include "ribbon_clearance.gdshaderinc"
#include "ribbon_steering.gdshaderinc"

uniform bool debris = false;
uniform float wind_seconds = -1.0;
uniform float trail_seconds = 0.68;
uniform float turn_seconds : hint_range(0.1, 2.0) = 0.55;
uniform vec3 meadow_source;
uniform vec3 ridge_source;

float next_random(inout uint seed) {
	seed = seed * 1664525u + 1013904223u;
	return float(seed >> 8u) / 16777216.0;
}

vec3 emission_point(vec3 randoms, vec2 along, vec2 across, vec3 eye) {
	if (debris) {
		vec3 ground = randoms.x < 0.5 ? meadow_source : ridge_source;
		ground.xz += (randoms.yz - 0.5) * 2.4;
		ground.y += 0.7;
		return ground;
	}
	float angle = TAU * randoms.x;
	float radius = sqrt(mix(ribbon_range.x * ribbon_range.x, ribbon_range.y * ribbon_range.y, randoms.y));
	vec2 horizontal = along * cos(angle) + across * sin(angle);
	return eye + normalize(vec3(horizontal.x, (randoms.z - 0.5) * 0.65, horizontal.y)) * radius;
}

void start() {
	uint seed = (NUMBER + 1u) * 747796405u ^ RANDOM_SEED;
	float a = next_random(seed);
	float b = next_random(seed);
	float c = next_random(seed);
	vec2 along = air_velocity / max(length(air_velocity), 0.001);
	vec3 birth = emission_point(vec3(a, b, c), along, vec2(-along.y, along.x), EMISSION_TRANSFORM[3].xyz);
	TRANSFORM = mat4(1.0);
	TRANSFORM[3].xyz = outside_tower(birth);
	VELOCITY = local_airflow(birth, wind_seconds >= 0.0 ? wind_seconds : TIME) * (debris ? 0.2 : 1.0);
	CUSTOM = vec4(0.0, b * TAU, 0.65 + 0.8 * c, step(0.955, next_random(seed)));
	if (!debris) {
		// Remaining fade and preferred side persist through the lifetime of this stroke.
		CUSTOM.yzw = vec3(0.0, 1.0, b < 0.5 ? -1.0 : 1.0);
	}
	float wall_gap = distance(birth.xz, tower_base_radius.xz) - cylinder_radius(birth.y);
	ACTIVE = next_random(seed) < AMOUNT_RATIO && birth.y > 0.1 && (debris || (wall_gap > 0.0 && obstacle_gap(birth) > ROUTE_CLEARANCE_M));
	COLOR = vec4(1.0, 1.0, 1.0, 0.0);
}

void process() {
	vec3 point = TRANSFORM[3].xyz;
	vec3 air = local_airflow(point, wind_seconds >= 0.0 ? wind_seconds : TIME);
	CUSTOM.x += DELTA;
	if (debris) {
		float flutter = sin(CUSTOM.y + CUSTOM.x * mix(6.3, 3.7, CUSTOM.w));
		air.y += length(air_velocity) * (0.15 + 0.12 * flutter) - mix(1.0, 0.55, CUSTOM.w);
		VELOCITY = mix(VELOCITY, air, 1.0 - exp(-DELTA * mix(2.4, 1.4, CUSTOM.w)));
		TRANSFORM[3].xyz = outside_tower(point + VELOCITY * DELTA);
	} else {
		TRANSFORM[3].xyz = advance_ribbon(point, air, CUSTOM.w, DELTA, turn_seconds, VELOCITY, CUSTOM.z);
	}
	if (TRANSFORM[3].y < 0.1) {
		ACTIVE = false;
	}
	float life = CUSTOM.x / LIFETIME;
	COLOR.a = smoothstep(0.0, 0.08, life) * (1.0 - smoothstep(0.72, 1.0, life));
	if (!debris) {
		float distance_m = distance(TRANSFORM[3].xyz, EMISSION_TRANSFORM[3].xyz);
		// A head outside the shell may still have visible history inside it.
		CUSTOM.y = distance_m > ribbon_range.y ? CUSTOM.y + DELTA : 0.0;
		COLOR.a *= CUSTOM.z;
		if (CUSTOM.y > trail_seconds || CUSTOM.z <= 0.0) {
			ACTIVE = false;
		}
	}
}
