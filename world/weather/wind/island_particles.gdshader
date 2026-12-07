shader_type particles;
render_mode disable_velocity, disable_force;
#include "airflow.gdshaderinc"
#include "ribbon_clearance.gdshaderinc"
#include "ribbon_steering.gdshaderinc"
#include "ribbon_weather.gdshaderinc"
#include "ribbon_emission.gdshaderinc"
#include "ribbon_coast.gdshaderinc"

uniform float wind_seconds = -1.0;
uniform float turn_seconds : hint_range(0.1, 2.0) = 0.55;
const int MAX_LITTER_SOURCES = 32;
uniform int litter_source_count;
uniform vec3 litter_sources[MAX_LITTER_SOURCES];
uniform vec4 litter_wind[MAX_LITTER_SOURCES];

vec3 litter_birth(int source, vec2 jitter) {
	vec3 ground = litter_sources[source];
	ground.xz += (jitter - 0.5) * 2.4;
	ground.y += 0.7;
	return ground;
}

vec3 random_triplet(inout uint seed) {
	float x = next_random(seed);
	float y = next_random(seed);
	return vec3(x, y, next_random(seed));
}

bool find_ribbon_birth(vec3 eye, float stand_off, bool seek_sea, inout uint seed, out vec3 birth, out vec2 wind, out bool coast) {
	coast = false;
	bool clear_air = false;
	for (int attempt = 0; attempt < BIRTH_ATTEMPTS; attempt++) {
		vec3 candidate = random_birth(random_triplet(seed), eye);
		vec2 candidate_wind = wind_at(candidate);
		float speed = length(candidate_wind);
		if (seek_sea && speed >= COASTAL_MIN_WIND) {
			vec3 sea_birth = candidate;
			if (coastal_birth(eye, stand_off, sea_birth)) {
				birth = sea_birth;
				wind = candidate_wind;
				coast = true;
				return true;
			}
		}
		if (!clear_air && speed > 0.3 && clear_birth(candidate)) {
			birth = candidate;
			wind = candidate_wind;
			clear_air = true;
			if (!seek_sea) { return true; }
		}
	}
	return clear_air;
}

bool start_litter(inout uint seed, float seconds, float admission, out vec3 position, out vec3 velocity,
		out vec4 custom, out vec4 color) {
	if (litter_source_count == 0) { return false; }
	vec3 randoms = random_triplet(seed);
	int source = min(int(randoms.x * float(litter_source_count)), litter_source_count - 1);
	vec4 forcing = litter_wind[source];
	if (admission >= forcing.z) { return false; }
	vec3 birth = litter_birth(source, randoms.yz);
	position = outside_tower(birth);
	velocity = airflow_for_wind(birth, seconds, forcing.xy) * 0.2;
	custom = vec4(0.0, randoms.y * TAU, 0.65 + 0.8 * randoms.z, step(0.955, next_random(seed)));
	color = vec4(float(source), 1.0, 1.0, 0.0);
	return true;
}

bool start_ribbon(vec3 eye, inout uint seed, float seconds, inout vec3 position, inout vec3 velocity, inout vec4 custom, inout vec4 color) {
	vec3 birth;
	vec2 wind;
	bool coast;
	uint coastal_seed = seed ^ 2481496717u;
	float stand_off = mix(SEA_STANDOFF_M.x, SEA_STANDOFF_M.y, next_random(coastal_seed));
	bool seek_sea = ribbon_ocean_bound && particle_kind == PARTICLE_STROKE
		&& (length(air_velocity) >= COASTAL_MIN_WIND || ribbon_wind_cell > 0.0)
		&& next_random(coastal_seed) < ribbon_coastal_share;
	if (!find_ribbon_birth(eye, stand_off, seek_sea, seed, birth, wind, coast)) { return false; }
	position = birth;
	vec3 air = airflow_for_wind(birth, seconds, wind);
	velocity = coast ? coastal_advection(air) : air * ribbon_motion_scale;
	float side = next_random(seed) < 0.5 ? -1.0 : 1.0;
	float mark = coast ? COASTAL_BRUSH_MARK : STRAIGHT_BRUSH_MARK;
	custom = vec4(0.0, 0.0, 1.0, side * mark);
	float speed = length(wind);
	float span = coast ? mix(SEA_STROKE_LENGTH_M.x, SEA_STROKE_LENGTH_M.y, smoothstep(8.0, 24.0, speed)) : stroke_length(speed);
	color = vec4(0.0, span * ribbon_length_scale, coast ? stand_off : 0.0, 0.0);
	return true;
}

void start() {
	uint seed = (NUMBER + 1u) * 747796405u ^ RANDOM_SEED;
	float admission = next_random(seed);
	ACTIVE = admission < AMOUNT_RATIO;
	if (ACTIVE) {
		TRANSFORM = mat4(1.0);
		float seconds = wind_seconds >= 0.0 ? wind_seconds : TIME;
		if (particle_kind == PARTICLE_LITTER) {
			ACTIVE = start_litter(seed, seconds, admission, TRANSFORM[3].xyz, VELOCITY, CUSTOM, COLOR);
		} else {
			ACTIVE = start_ribbon(EMISSION_TRANSFORM[3].xyz, seed, seconds, TRANSFORM[3].xyz, VELOCITY, CUSTOM, COLOR);
		}
	}
}

vec3 step_litter(vec3 point, float seconds, float dt, vec4 custom, vec2 wind, inout vec3 velocity) {
	vec3 air = airflow_for_wind(point, seconds, wind);
	float flutter = sin(custom.y + custom.x * mix(6.3, 3.7, custom.w));
	air.y += length(wind) * (0.15 + 0.12 * flutter) - mix(1.0, 0.55, custom.w);
	velocity = mix(velocity, air, 1.0 - exp(-dt * mix(2.4, 1.4, custom.w)));
	return outside_tower(point + velocity * dt);
}

vec3 step_ribbon(vec3 point, float seconds, float dt, float stand_off, inout vec4 custom, inout vec3 velocity) {
	vec3 air = airflow_for_wind(point, seconds, wind_at(point));
	if (abs(custom.w) >= COASTAL_BRUSH_MARK) {
		return advance_coastal_ribbon(point, air, seconds, dt, stand_off, turn_seconds, velocity, custom);
	}
	return advance_ribbon(point, air * ribbon_motion_scale, sign(custom.w), dt, turn_seconds, velocity, custom.z);
}

void record_ribbon_step(vec3 point, float seconds, float dt, vec3 eye, inout vec3 position,
		inout vec4 custom, inout vec4 color, inout vec3 velocity, inout bool active) {
	position = step_ribbon(point, seconds, dt, color.b, custom, velocity);
	custom.y += distance(point, position);
	// Each skinned section carries the arc and time at which the head passed through it.
	color.r = custom.y;
	color.a = custom.x;
	const float TRAIL_SCREEN_MARGIN = 2.0;
	float limit = ribbon_range.y + color.g + TRAIL_SCREEN_MARGIN;
	if (distance(position, eye) > limit || custom.z <= 0.0 || (coastal_elevation(position) < 0.1 && color.b <= 0.0)) {
		active = false;
	}
}

void process() {
	vec3 point = TRANSFORM[3].xyz;
	float seconds = wind_seconds >= 0.0 ? wind_seconds : TIME;
	CUSTOM.x += DELTA;
	if (particle_kind == PARTICLE_LITTER) {
		int source = int(COLOR.r);
		vec4 forcing = litter_wind[source];
		if (source < litter_source_count && forcing.w > 0.0) {
			float life = CUSTOM.x / LIFETIME;
			COLOR.a = smoothstep(0.0, 0.08, life) * (1.0 - smoothstep(0.72, 1.0, life));
			TRANSFORM[3].xyz = step_litter(point, seconds, DELTA, CUSTOM, forcing.xy, VELOCITY);
			if (coastal_elevation(TRANSFORM[3].xyz) < 0.1) { ACTIVE = false; }
		} else {
			ACTIVE = false;
		}
	} else {
		record_ribbon_step(point, seconds, DELTA, EMISSION_TRANSFORM[3].xyz, TRANSFORM[3].xyz, CUSTOM, COLOR, VELOCITY, ACTIVE);
	}
}
