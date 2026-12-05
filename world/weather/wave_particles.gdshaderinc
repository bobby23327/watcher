#include "res://world/weather/coastal_grid.gdshaderinc"

uniform sampler2D coastal_bed : hint_default_white, repeat_disable, filter_linear;
uniform bool voyage_open_water = false;
uniform vec4 voyage_shelf_domain = vec4(0.0);
uniform vec4 voyage_shelf_axes = vec4(1.0, 0.0, 0.0, 1.0);
uniform sampler2D voyage_shelf : hint_default_black, repeat_disable, filter_linear;

const vec2 BED_DEPTH_RANGE_M = vec2(-2.0, 48.0);
const vec2 SHOALING_DEPTH_M = vec2(1.0, 11.0);
const float WIND_FETCH_PROBE_STEP_M = 8.0;
const int WIND_FETCH_PROBES = 4;

float sounding_spacing_m() {
    return coastal_grid.x > 0.0 ? 1.0 / (coastal_grid.x * float(textureSize(coastal_bed, 0).x)) : 1.0;
}

float voyage_shelf_depth(vec2 point, out float coverage) {
	coverage = 0.0;
	if (voyage_shelf_domain.x <= 0.0) return BED_DEPTH_RANGE_M.y;
	vec2 aligned = vec2(dot(point, voyage_shelf_axes.xy), dot(point, voyage_shelf_axes.zw));
	vec2 uv = aligned * voyage_shelf_domain.xy + voyage_shelf_domain.zw;
	if (any(lessThanEqual(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) return BED_DEPTH_RANGE_M.y;
	const float SHELF_EDGE_BLEND_M = 16.0;
	vec2 edge = min(uv, 1.0 - uv) / voyage_shelf_domain.xy;
	coverage = smoothstep(0.0, SHELF_EDGE_BLEND_M, min(edge.x, edge.y));
	return mix(BED_DEPTH_RANGE_M.y, textureLod(voyage_shelf, uv, 0.0).r, coverage);
}

bool outside_coastal_survey(vec2 uv) {
	return any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)));
}

vec4 coastal_bed_sample(vec2 world_xz) {
	vec2 uv = survey_uv(world_xz, textureSize(coastal_bed, 0));
	if (voyage_open_water && outside_coastal_survey(uv)) {
		float coverage;
		float depth = voyage_shelf_depth(world_xz, coverage);
		float encoded = (depth - BED_DEPTH_RANGE_M.x) / (BED_DEPTH_RANGE_M.y - BED_DEPTH_RANGE_M.x);
		return vec4(encoded, 0.0, 0.0, -depth);
	}
	return textureLod(coastal_bed, uv, 0.0);
}

vec2 coastal_sounding(vec2 world_xz) {
	vec2 encoded = coastal_bed_sample(world_xz).rg;
	return vec2(mix(BED_DEPTH_RANGE_M.x, BED_DEPTH_RANGE_M.y, encoded.r), encoded.g);
}

float coastal_bed_depth_m(vec2 world_xz) {
	return coastal_sounding(world_xz).x;
}

float local_wind_exposure(vec2 point, vec2 heading) {
	if (voyage_open_water) {
		vec2 uv = survey_uv(point, textureSize(coastal_bed, 0));
		vec2 reach = coastal_grid.xy * WIND_FETCH_PROBE_STEP_M * float(WIND_FETCH_PROBES);
		if (any(lessThan(uv, -reach)) || any(greaterThan(uv, vec2(1.0) + reach))) return 1.0;
	}
	float shelter = 0.0;
	for (int i = 1; i <= WIND_FETCH_PROBES; i++) {
		float depth = coastal_bed_depth_m(point - heading * (WIND_FETCH_PROBE_STEP_M * float(i)));
		float land = 1.0 - smoothstep(-1.4, 0.3, depth);
		shelter = max(shelter, land * (1.0 - 0.17 * float(i)));
	}
	return 1.0 - shelter;
}

float seabed_shoaling_weight(float depth_m) {
	return 1.0 - smoothstep(SHOALING_DEPTH_M.x, SHOALING_DEPTH_M.y, depth_m);
}
uniform sampler2D particle_wave_field : hint_default_black, repeat_disable, filter_linear;
uniform vec2 particle_wave_times = vec2(0.0, 1.0);
uniform float particle_wave_gain = 0.0;
const float PARTICLE_CELL_METERS = 2.0;

float packet_height(vec2 uv, float blend) {
	float earlier = textureLod(particle_wave_field, uv, 0.0).r;
	float later = textureLod(particle_wave_field, uv + vec2(0.0, 0.5), 0.0).r;
	return mix(earlier, later, blend);
}

vec3 particle_wave_surface_at_offset(vec2 world_xz, float clock, float offset_s) {
	if (particle_wave_gain <= 0.0) {
		return vec3(0.0);
	}
	vec2 size = vec2(textureSize(particle_wave_field, 0));
	vec2 grid = world_xz / PARTICLE_CELL_METERS + size.x * 0.5;
	if (any(lessThan(grid, vec2(1.0))) || any(greaterThan(grid, vec2(size.x - 1.0)))) {
		return vec3(0.0);
	}
	vec2 uv = grid / size;
	vec2 texel = 1.0 / size;
	// Authored fixtures can provide absolute endpoint times. The live solver publishes
	// a relative lower endpoint and the negated interval so long clocks retain sub-frame motion.
	bool relative = particle_wave_times.y < 0.0;
	float elapsed = (relative ? offset_s : clock) - particle_wave_times.x;
	float interval = relative ? -particle_wave_times.y : max(particle_wave_times.y - particle_wave_times.x, 0.0001);
	float blend = clamp(elapsed / interval, 0.0, 1.0);
	float dx = packet_height(uv + vec2(texel.x, 0.0), blend) - packet_height(uv - vec2(texel.x, 0.0), blend);
	float dz = packet_height(uv + vec2(0.0, texel.y), blend) - packet_height(uv - vec2(0.0, texel.y), blend);
	return particle_wave_gain * vec3(packet_height(uv, blend), vec2(dx, dz) / (2.0 * PARTICLE_CELL_METERS));
}

vec3 particle_wave_surface(vec2 world_xz, float clock) {
	return particle_wave_surface_at_offset(world_xz, clock, 0.0);
}
