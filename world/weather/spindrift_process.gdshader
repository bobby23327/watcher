shader_type particles;
render_mode disable_velocity, disable_force;

uniform vec2 observer_heading = vec2(0.0, -1.0);
uniform float sea_activity = 1.0;
uniform float driving_rain = 0.0;
uniform float wall_spray = 0.0;
uniform bool wavelet_splashes = true;

const uint DROPLETS_PER_GUST = 8u;
const int SOURCE_ATTEMPTS = 3;
const float PATCH_REACH_M = 53.0;
const float SPRAY_GRAVITY_MPS2 = 9.81;
const float DETACHMENT_HEIGHT_M = 0.045;
const float REENTRY_TOLERANCE_M = 0.045;
const vec2 GUST_SELECTION = vec2(0.35, 0.83);
const vec2 GUST_SCATTER_M = vec2(0.38, 1.85);
const vec2 FAIR_STORM_EMISSION_CHANCE = vec2(0.16, 1.0);
uniform vec2 air_velocity = vec2(3.24, -2.34);
const vec2 BEAD_DRAG_PER_SECOND = vec2(0.65, 1.45);
const vec2 MIST_DRAG_PER_SECOND = vec2(4.2, 7.0);
const float MAX_MIST_FRACTION = 0.44;
const vec2 WIND_TRAIL_SPEED_MPS = vec2(11.0, 18.0);
const vec2 STORM_SPRAY_BLEND = vec2(0.40, 0.85);
const vec2 WIND_TRAIL_LIFETIME_S = vec2(1.15, 1.60);
const float WIND_TRAIL_DETACHMENT_M = 0.20;
const float WIND_TRAIL_MAX_SHARE = 0.68;
const vec2 RETURN_IMPACT_SPEED_MPS = vec2(0.65, 2.50);
const vec2 RETURN_SPLASH_LIFETIME_S = vec2(0.24, 0.38);
const float RETURN_SPLASH_HEIGHT_M = 0.022;
const float RETURN_SPLASH_MIN_SHORE_DISTANCE_M = 1.0;
const float RETURN_SPLASH_DRIFT_SHARE = 0.16;

#include "res://world/weather/spindrift_parcels.gdshaderinc"
#include "res://world/weather/spindrift_sources.gdshaderinc"
#include "res://world/weather/spindrift_wavelets.gdshaderinc"

float mist_size(float size, float wind_speed, float breaking, inout uint seed) {
	float share = WIND_TRAIL_MAX_SHARE * smoothstep(STORM_SPRAY_BLEND.x, STORM_SPRAY_BLEND.y, max(squall, wall_spray));
	share *= smoothstep(WIND_TRAIL_SPEED_MPS.x, WIND_TRAIL_SPEED_MPS.y, wind_speed);
	share *= smoothstep(0.26, 0.62, breaking);
	return draw_random(seed) < share ? WIND_TRAIL_SIZE_OFFSET - size : -max(size, 0.0001);
}

void release_spray(SurfaceParcel parcel, vec2 wind, float size, float kick, inout uint seed,
		out mat4 pose, out vec3 velocity, out vec4 state, out vec4 appearance) {
	float wind_speed = length(air_velocity);
	bool mist = draw_random(seed) < (MAX_MIST_FRACTION + 0.09 * driving_rain) * smoothstep(2.0, 12.0, wind_speed);
	float encoded_size = mist ? mist_size(size, wind_speed, parcel.breaking, seed) : size;
	float lift = is_wind_trail(encoded_size) ? WIND_TRAIL_DETACHMENT_M : DETACHMENT_HEIGHT_M;
	pose = mat4(1.0);
	pose[3].xyz = (inverse(coast_from_world) * vec4(parcel.position + vec3(0.0, lift, 0.0), 1.0)).xyz;
	velocity = transpose(mat3(coast_from_world)) * launch_velocity(parcel, wind, size, kick);
	state = vec4(parcel.source, 0.0, encoded_size);
	float lifetime_s = mist ? mix(0.73, 1.0, size) : mix(0.39, 0.70, size);
	if (is_wind_trail(encoded_size)) lifetime_s = mix(WIND_TRAIL_LIFETIME_S.x, WIND_TRAIL_LIFETIME_S.y, size);
	appearance = vec4(kick, lifetime_s, parcel.span, parcel.breaking);
}

void start() {
	uint seed = mix_bits(NUMBER + RANDOM_SEED);
	float wind_forcing = smoothstep(PATCH_REACH_WIND_MPS.x, PATCH_REACH_WIND_MPS.y, length(air_velocity));
	float weather = mix(max(max(squall, wall_spray), wind_forcing), 1.0, 0.17 * driving_rain);
	float chance = mix(FAIR_STORM_EMISSION_CHANCE.x, FAIR_STORM_EMISSION_CHANCE.y, weather) * sea_activity;
	ACTIVE = draw_random(seed) < chance;
	if (ACTIVE) {
		float size = draw_random(seed);
		float kick = draw_random(seed);
		vec2 wind = normalize(ocean_wind);
		SurfaceParcel parcel;
		uint cluster = mix_bits(NUMBER / DROPLETS_PER_GUST + RANDOM_SEED);
		ACTIVE = find_breaker((coast_from_world * EMISSION_TRANSFORM[3]).xz, wind, cluster, seed, parcel);
		if (ACTIVE) release_spray(parcel, wind, size, kick, seed, TRANSFORM, VELOCITY, CUSTOM, COLOR);
	}
	if (!ACTIVE && wavelet_splashes) {
		vec2 observer = (coast_from_world * EMISSION_TRANSFORM[3]).xz;
		SurfaceParcel parcel;
		float strength;
		ACTIVE = find_wavelet(observer, NUMBER, seed, parcel, strength);
		if (ACTIVE) release_wavelet(parcel, normalize(air_velocity), strength, draw_random(seed), TRANSFORM, VELOCITY, CUSTOM, COLOR);
	}
}

vec3 air_transport(vec3 velocity, vec3 wind, float encoded_size, float age, float dt) {
	bool mist = encoded_size < 0.0;
	vec2 drag_range = mist ? MIST_DRAG_PER_SECOND : BEAD_DRAG_PER_SECOND;
	float drag = mix(drag_range.y, drag_range.x, spray_size(encoded_size));
	// Air rising over the breaking crest briefly carries the atomized sheet.
	float updraft = mist ? 0.16 * length(wind) * (1.0 - smoothstep(0.0, 0.46, age)) : 0.0;
	vec3 terminal = vec3(wind.x, updraft - SPRAY_GRAVITY_MPS2 / drag, wind.z);
	return mix(terminal, velocity, exp(-drag * dt));
}

void align_to_flight(inout mat4 pose, vec3 along) {
	vec3 flight = length(along) > 0.001 ? normalize(along) : vec3(0, 1, 0);
	vec3 reference = abs(flight.y) < 0.98 ? vec3(0, 1, 0) : vec3(0, 0, 1);
	pose[0].xyz = flight;
	pose[1].xyz = normalize(cross(flight, reference));
	pose[2].xyz = cross(flight, pose[1].xyz);
}

bool can_splash(vec3 local, float water, vec3 velocity, vec4 appearance) {
	float storm = smoothstep(STORM_SPRAY_BLEND.x, STORM_SPRAY_BLEND.y, squall);
	float downward_speed = -(mat3(coast_from_world) * velocity).y;
	float impact = smoothstep(RETURN_IMPACT_SPEED_MPS.x, RETURN_IMPACT_SPEED_MPS.y, downward_speed);
	return appearance.r < storm * impact * sea_activity
		&& surveyed_shore_distance(local.xz) > RETURN_SPLASH_MIN_SHORE_DISTANCE_M
		&& tide_pool_ocean_alpha(local.xz, water) > 0.5;
}

void begin_return_splash(inout mat4 pose, inout vec3 velocity, inout vec4 parcel, inout vec4 appearance, float height) {
	mat3 world_from_coast = transpose(mat3(coast_from_world));
	pose[0].xyz = world_from_coast[0];
	pose[1].xyz = world_from_coast[1];
	pose[2].xyz = world_from_coast[2];
	pose[3].xyz += world_from_coast[1] * height;
	velocity = (velocity - world_from_coast[1] * dot(velocity, world_from_coast[1])) * RETURN_SPLASH_DRIFT_SHARE;
	appearance.g = mix(RETURN_SPLASH_LIFETIME_S.x, RETURN_SPLASH_LIFETIME_S.y, parcel.w);
	parcel.z = 0.0;
	parcel.w += RETURN_SPLASH_SIZE_OFFSET;
}

void advance_surface_splash(inout mat4 pose, vec3 velocity, inout vec4 state, float span, float dt, float lift_m) {
	pose[3].xyz += velocity * dt;
	vec3 local = (coast_from_world * pose[3]).xyz;
	float water = track_surface(local, span, state.xy);
	pose[3].xyz += pose[1].xyz * (water - local.y + lift_m);
}

bool advance_spray(inout mat4 pose, inout vec3 velocity, inout vec4 state, inout vec4 appearance, float dt) {
	state.z += dt;
	if (state.z >= appearance.g) return false;
	if (is_wavelet_splash(state.w) || is_return_splash(state.w)) {
		float lift_m = is_wavelet_splash(state.w) ? 0.0 : RETURN_SPLASH_HEIGHT_M;
		advance_surface_splash(pose, velocity, state, appearance.b, dt, lift_m);
		return true;
	}
	vec3 wind = transpose(mat3(coast_from_world)) * vec3(air_velocity.x, 0.0, air_velocity.y);
	vec3 previous = velocity;
	velocity = air_transport(previous, wind, state.w, state.z - dt, dt);
	pose[3].xyz += 0.5 * (previous + velocity) * dt;
	vec3 flight = state.w < 0.0 ? velocity + wind : velocity;
	align_to_flight(pose, is_wind_trail(state.w) ? wind : flight);
	vec3 local = (coast_from_world * pose[3]).xyz;
	float water = track_surface(local, appearance.b, state.xy);
	float lift = water + RETURN_SPLASH_HEIGHT_M - local.y;
	if (local.y > water - REENTRY_TOLERANCE_M) return true;
	if (state.w < 0.0 || !can_splash(local, water, velocity, appearance)) return false;
	begin_return_splash(pose, velocity, state, appearance, lift);
	return true;
}

void process() {
	// The emission sample already uses this tick's wave clock.
	if (ACTIVE && !RESTART) ACTIVE = advance_spray(TRANSFORM, VELOCITY, CUSTOM, COLOR, DELTA);
}
