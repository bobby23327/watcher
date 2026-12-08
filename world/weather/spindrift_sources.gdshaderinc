#include "res://world/weather/crest_breaking_surface.gdshaderinc"
#include "res://world/weather/foam_transport_domain.gdshaderinc"

struct SurfaceParcel {
	vec2 source;
	vec3 position;
	vec2 gradient;
	mat2 mapping;
	float span;
	float depth_m;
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

const float WIND_PATCH_REACH_M = 116.0;
const vec2 PATCH_REACH_WIND_MPS = vec2(10.0, 24.0);
const vec2 PATCH_FORWARD_WEIGHTS = vec2(0.45, 0.55);
const float PATCH_BEHIND_OFFSET_M = 2.0;
const vec2 PATCH_LATERAL_SPREAD = vec2(6.0, 0.60);

vec2 candidate_site(vec2 observer, uint cluster, vec2 jitter) {
	float forward = draw_random(cluster);
	float open_wind = voyage_open_water
			? smoothstep(PATCH_REACH_WIND_MPS.x, PATCH_REACH_WIND_MPS.y, length(air_velocity)) : 0.0;
	// Open-ocean swells break across a wider field than a narrow coastal surf belt; bias near while reaching midground swells.
	float reach_m = mix(PATCH_REACH_M, WIND_PATCH_REACH_M, open_wind);
	float dist_t = mix(forward, forward * (PATCH_FORWARD_WEIGHTS.x + PATCH_FORWARD_WEIGHTS.y * forward), open_wind);
	float distance_m = dist_t * reach_m - PATCH_BEHIND_OFFSET_M;
	float lateral = (draw_random(cluster) * 2.0 - 1.0) * (PATCH_LATERAL_SPREAD.x + PATCH_LATERAL_SPREAD.y * distance_m);
	vec2 cross_heading = vec2(-observer_heading.y, observer_heading.x);
	return observer + distance_m * observer_heading + lateral * cross_heading + jitter;
}

SurfaceParcel sample_parcel(vec2 source) {
	SurfaceParcel parcel;
	parcel.source = source;
	parcel.span = swell_grid_span_at(source);
	vec3 displacement;
	vec4 hill;
	mat2 unrestricted_mapping;
	sample_breaking_surface(source, parcel.span, wave_clock, displacement, parcel.gradient, parcel.mapping, hill, unrestricted_mapping);
	parcel.position = vec3(source.x, 0.0, source.y) + displacement;
	vec2 shore_uv = survey_uv(parcel.position.xz, textureSize(shore_distance, 0));
	bool remote = voyage_open_water && outside_coastal_survey(shore_uv);
	float mean_height = tide_mean_height(source, parcel.position.xz);
	parcel.depth_m = coastal_bed_depth_m(parcel.position.xz) + mean_height;
	float instability = parcel_breaking_weight(source, hill, displacement.y, unrestricted_mapping, parcel.gradient, parcel.depth_m);
	parcel.breaking = crest_front_breaking(source, instability);
	parcel.breaking *= remote ? smoothstep(0.0, 0.45, parcel.depth_m + parcel.position.y)
			: smoothstep(-0.2, 1.3, surveyed_shore_distance(parcel.position.xz));
	parcel.position.y += mean_height;
	parcel.breaking *= tide_pool_ocean_alpha(parcel.position.xz, parcel.position.y);
	return parcel;
}

vec3 parcel_orbit_at_offset(SurfaceParcel parcel, float offset_s) {
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	sample_swell_surface_at_offset(parcel.source, parcel.span, offset_s, displacement, gradient, mapping);
	displacement.y += tide_mean_height(parcel.source, parcel.source + displacement.xz);
	return displacement;
}

vec3 orbital_velocity(SurfaceParcel parcel) {
	float interval = fft_snapshot_timing.y;
	float lower_offset = -fft_snapshot_timing.x * interval;
	vec3 lower = parcel_orbit_at_offset(parcel, lower_offset);
	vec3 upper = parcel_orbit_at_offset(parcel, lower_offset + interval);
	float clock_rate = mix(0.10, 1.0, sea_activity);
	vec3 travel = (upper - lower) / interval;
	travel.y += ocean_hill_vertical_speed(parcel.source);
	return travel * clock_rate;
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

