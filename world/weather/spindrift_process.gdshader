shader_type particles;
render_mode disable_velocity, disable_force;

#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/foam_transport_domain.gdshaderinc"

uniform vec2 observer_heading = vec2(0.0, -1.0);
uniform float sea_activity = 1.0;
uniform float driving_rain = 0.0;

const uint DROPLETS_PER_GUST = 8u;
const int SOURCE_ATTEMPTS = 3;
const float PATCH_REACH_M = 53.0;
const float WATER_VELOCITY_INTERVAL_S = 0.045;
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

struct SurfaceParcel {
	vec2 source;
	vec3 position;
	vec2 gradient;
	mat2 mapping;
	float span;
	float breaking;
};

uint mix_bits(uint state) {
	state ^= state >> 16u;
	state *= 0x7feb352du;
	state ^= state >> 15u;
	state *= 0x846ca68bu;
	return state ^ (state >> 16u);
}

float draw_random(inout uint state) {
	state = mix_bits(state + 1u);
	return float(state >> 8u) / 16777216.0;
}

vec2 candidate_site(vec2 observer, uint cluster, vec2 jitter) {
	float forward = draw_random(cluster);
	float distance_m = forward * PATCH_REACH_M - 2.0;
	float lateral = (draw_random(cluster) * 2.0 - 1.0) * (6.0 + 0.60 * distance_m);
	vec2 cross_heading = vec2(-observer_heading.y, observer_heading.x);
	return observer + distance_m * observer_heading + lateral * cross_heading + jitter;
}

SurfaceParcel sample_parcel(vec2 source) {
	SurfaceParcel parcel;
	parcel.source = source;
	parcel.span = swell_grid_span_at(source);
	vec3 displacement;
	sample_swell_surface(source, parcel.span, displacement, parcel.gradient, parcel.mapping);
	parcel.position = vec3(source.x, 0.0, source.y) + displacement;
	float coast = surveyed_shore_distance(parcel.position.xz);
	vec2 slope = ocean_world_gradient(parcel.mapping, parcel.gradient);
	float mean_height = tide_mean_height(source, parcel.position.xz);
	float depth_m = coastal_bed_depth_m(parcel.position.xz) + mean_height;
	float instability = swell_breaking_weight(parcel.position.y, 1.0 - determinant(parcel.mapping), slope, depth_m);
	parcel.breaking = crest_front_breaking(source, instability);
	parcel.breaking *= smoothstep(-0.2, 1.3, coast);
	parcel.position.y += mean_height;
	parcel.breaking *= tide_pool_ocean_alpha(parcel.position.xz, parcel.position.y);
	return parcel;
}

vec3 orbital_velocity(SurfaceParcel parcel) {
	vec3 previous;
	vec2 gradient;
	mat2 mapping;
	sample_swell_surface_at(parcel.source, parcel.span, wave_clock - WATER_VELOCITY_INTERVAL_S, previous, gradient, mapping);
	previous += vec3(parcel.source.x, 0.0, parcel.source.y);
	previous.y += tide_mean_height(parcel.source, previous.xz);
	float clock_rate = mix(0.10, 1.0, sea_activity);
	return (parcel.position - previous) * (clock_rate / WATER_VELOCITY_INTERVAL_S);
}

vec3 launch_velocity(SurfaceParcel parcel, vec2 wind, float size_noise, float impulse_noise) {
	vec2 sideways = vec2(-wind.y, wind.x);
	vec2 gust = air_velocity * 0.22 + sideways * (impulse_noise - 0.5) * 1.4;
	float jet = mix(1.55, 4.0, impulse_noise) * mix(0.62, 1.0, squall) * (0.70 + 0.45 * parcel.breaking);
	return orbital_velocity(parcel) + vec3(gust.x, jet, gust.y) * mix(0.83, 1.17, size_noise);
}

bool find_breaker(vec2 observer, vec2 wind, uint cluster, inout uint seed, out SurfaceParcel parcel) {
	vec2 crosswind = vec2(-wind.y, wind.x);
	vec2 jitter = (draw_random(seed) - 0.5) * wind * GUST_SCATTER_M.x + (draw_random(seed) - 0.5) * crosswind * GUST_SCATTER_M.y;
	float threshold = mix(GUST_SELECTION.x, GUST_SELECTION.y, draw_random(seed));
	for (int attempt = 0; attempt < SOURCE_ATTEMPTS; attempt++) {
		parcel = sample_parcel(candidate_site(observer, cluster, jitter));
		if (parcel.breaking > threshold) {
			return true;
		}
		cluster = mix_bits(cluster + 1u);
	}
	return false;
}

void start() {
	uint seed = mix_bits(NUMBER + RANDOM_SEED);
	float weather = mix(squall, 1.0, 0.17 * driving_rain);
	float chance = mix(FAIR_STORM_EMISSION_CHANCE.x, FAIR_STORM_EMISSION_CHANCE.y, weather) * sea_activity;
	ACTIVE = draw_random(seed) < chance;
	if (ACTIVE) {
		float seed_size = draw_random(seed);
		float seed_kick = draw_random(seed);
		vec2 wind = normalize(ocean_wind);
		SurfaceParcel parcel;
		ACTIVE = find_breaker((coast_from_world * EMISSION_TRANSFORM[3]).xz, wind, mix_bits(NUMBER / DROPLETS_PER_GUST + RANDOM_SEED), seed, parcel);
		if (ACTIVE) {
			float wind_speed = length(air_velocity);
			bool mist = draw_random(seed) < (MAX_MIST_FRACTION + 0.09 * driving_rain) * smoothstep(2.0, 12.0, wind_speed);
			TRANSFORM = mat4(1.0);
			TRANSFORM[3].xyz = (inverse(coast_from_world) * vec4(parcel.position + vec3(0.0, DETACHMENT_HEIGHT_M, 0.0), 1.0)).xyz;
			VELOCITY = transpose(mat3(coast_from_world)) * launch_velocity(parcel, wind, seed_size, seed_kick);
			// A negative size marks a mist parcel for both transport and rendering.
			CUSTOM = vec4(parcel.source, 0.0, mist ? -max(seed_size, 0.0001) : seed_size);
			float lifetime_s = mist ? mix(0.73, 1.0, seed_size) : mix(0.39, 0.70, seed_size);
			COLOR = vec4(seed_kick, lifetime_s, parcel.span, parcel.breaking);
		}
	}
}

float track_surface(vec3 point, float span, inout vec2 source) {
	vec2 barrier = tide_pool_barrier(point.xz);
	if (barrier.g > 0.0 && u_WaveEnvelope <= barrier.r) return tide_pool_state(point.xz).r;
	vec3 wave;
	vec2 gradient;
	mat2 mapping;
	sample_swell_surface(source, span, wave, gradient, mapping);
	vec2 correction = ocean_parcel_step(mapping, point.xz - source - wave.xz);
	source += correction;
	return tide_mean_height(source, point.xz) + wave.y + dot(gradient, correction);
}

vec3 air_transport(vec3 velocity, vec2 wind, float size, float age, float dt) {
	bool mist = size < 0.0;
	vec2 drag_range = mist ? MIST_DRAG_PER_SECOND : BEAD_DRAG_PER_SECOND;
	float drag = mix(drag_range.y, drag_range.x, abs(size));
	// Air rising over the breaking crest briefly carries the atomized sheet.
	float updraft = mist ? 0.16 * length(wind) * (1.0 - smoothstep(0.0, 0.46, age)) : 0.0;
	vec3 terminal = vec3(wind.x, updraft - SPRAY_GRAVITY_MPS2 / drag, wind.y);
	return mix(terminal, velocity, exp(-drag * dt));
}

void process() {
	// The emission sample already uses this tick's wave clock.
	if (ACTIVE && !RESTART) {
		vec2 wind = (transpose(mat3(coast_from_world)) * vec3(air_velocity.x, 0.0, air_velocity.y)).xz;
		vec3 previous = VELOCITY;
		VELOCITY = air_transport(previous, wind, CUSTOM.w, CUSTOM.z, DELTA);
		TRANSFORM[3].xyz += 0.5 * (previous + VELOCITY) * DELTA;
		vec3 along = CUSTOM.w < 0.0 ? VELOCITY + vec3(wind.x, 0.0, wind.y) : VELOCITY;
		vec3 flight = length(along) > 0.001 ? normalize(along) : vec3(0, 1, 0);
		vec3 reference = abs(flight.y) < 0.98 ? vec3(0, 1, 0) : vec3(0, 0, 1);
		TRANSFORM[0].xyz = flight;
		TRANSFORM[1].xyz = normalize(cross(flight, reference));
		TRANSFORM[2].xyz = cross(flight, TRANSFORM[1].xyz);
		CUSTOM.z += DELTA;
		vec3 local = (coast_from_world * TRANSFORM[3]).xyz;
		float water = track_surface(local, COLOR.b, CUSTOM.xy);
		ACTIVE = CUSTOM.z < COLOR.g && local.y > water - REENTRY_TOLERANCE_M;
	}
}
