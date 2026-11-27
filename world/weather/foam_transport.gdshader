shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/foam_transport_domain.gdshaderinc"
#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"
#include "res://world/weather/shore_impact/coast_impact.gdshaderinc"

uniform sampler2D previous_foam : hint_default_transparent, repeat_disable, filter_linear;
uniform float step_seconds = 0.0;
uniform float previous_wave_clock = 0.0;
uniform float calm = 0.0;

const float BUBBLE_DECAY_PER_SECOND = 2.65;
const float FILM_DECAY_PER_SECOND = 0.57;
const float SHORE_FILM_DECAY_PER_SECOND = 0.32;
const float IMPACT_SUPPLY_PER_SECOND = 5.5;
const float SAND_WETTING_PER_SECOND = 2.1;
const float SAND_DRAINAGE_PER_SECOND = 0.79;
const float FILM_YIELD = 0.27;
const float BREAKER_SUPPLY_PER_SECOND = 3.2;
const vec2 RETURN_FLIGHT_S = vec2(0.48, 1.28);
const vec2 RETURN_REACH_M = vec2(2.1, 4.4);
const float RETURN_DRAIN_S = 2.6;
const vec2 PLUNGE_LANDING_DEPTH_M = vec2(0.55, 2.50);
const vec2 WET_MARGIN_METERS = vec2(-0.7, 1.0);
const int SURFACE_INVERSE_STEPS = 3;
const float PARCEL_TOLERANCE_METERS = 0.012;
const float MIN_TRACKED_PARCEL_AREA = 0.18;
const float MAX_STENCIL_STRETCH = 2.0;
const float MAX_CONCENTRATION_RATE = 1.8;
const float WIND_AXIS_BIAS = 0.36;
const vec2 BUBBLE_DIFFUSIVITY_M2PS = vec2(0.13, 0.055);
const vec2 FILM_ALONG_M2PS = vec2(1.05, 2.1);
const vec2 FILM_ACROSS_M2PS = vec2(0.22, 0.42);
const float MAX_DIFFUSED_FRACTION = 0.85;

struct FoamSurface {
	vec2 source;
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	float grid_span;
	float local_crest_m;
};

vec2 bounded_foam_offset(vec2 delta, float limit) {
	return delta * min(1.0, limit / max(length(delta), 0.00001));
}

FoamSurface foam_surface_at(vec2 p) {
	FoamSurface surface;
	surface.source = p;
	float attenuation = 1.0;
	for (int i = 0; i < SURFACE_INVERSE_STEPS; i++) {
		surface.grid_span = swell_grid_span_at(surface.source);
		attenuation = sample_swell_orbits_at(surface.source, surface.grid_span, wave_clock, surface.displacement, surface.gradient, surface.mapping);
		vec2 residual = surface.source + surface.displacement.xz - p;
		if (i == SURFACE_INVERSE_STEPS - 1 || dot(residual, residual) < PARCEL_TOLERANCE_METERS * PARCEL_TOLERANCE_METERS) {
			break;
		}
		surface.source -= ocean_parcel_step(surface.mapping, residual);
	}
	surface.local_crest_m = apply_local_surface(surface.source, attenuation, wave_clock, surface.mapping, surface.displacement, surface.gradient);
	return surface;
}

vec3 foam_from_history(vec2 uv) {
	float in_bounds = float(all(equal(uv, clamp(uv, vec2(0.0), vec2(1.0)))));
	return texture(previous_foam, uv).rgb * in_bounds;
}

vec2 principal_spread_axis(mat2 mapping, vec2 wind) {
	// J Jᵀ contains stretch in world space. Wind sets the preferred axis on an unstrained surface.
	vec2 x_row = vec2(mapping[0].x, mapping[1].x);
	vec2 z_row = vec2(mapping[0].y, mapping[1].y);
	float difference = dot(x_row, x_row) - dot(z_row, z_row) + WIND_AXIS_BIAS * (wind.x * wind.x - wind.y * wind.y);
	float shear = 2.0 * (dot(x_row, z_row) + WIND_AXIS_BIAS * wind.x * wind.y);
	float gap = length(vec2(difference, shear));
	if (gap < 0.00001) {
		return wind;
	}
	return normalize((difference >= 0.0) ? vec2(gap + difference, shear) : vec2(shear, gap - difference));
}

vec3 progressive_blur(vec2 origin, mat2 pullback, vec2 along, float cell_m) {
	vec2 film = vec2(mix(FILM_ALONG_M2PS.x, FILM_ALONG_M2PS.y, squall), mix(FILM_ACROSS_M2PS.x, FILM_ACROSS_M2PS.y, squall));
	// Enlarging the stencil on a long frame keeps every diffusion weight positive.
	float radius = max(cell_m, sqrt(2.0 * (film.x + film.y) * step_seconds / MAX_DIFFUSED_FRACTION));
	vec3 along_weight = vec3(BUBBLE_DIFFUSIVITY_M2PS.x, film.xx) * (step_seconds / (radius * radius));
	vec3 across_weight = vec3(BUBBLE_DIFFUSIVITY_M2PS.y, film.yy) * (step_seconds / (radius * radius));
	vec2 center_uv = foam_field_uv(origin);
	vec2 major = bounded_foam_offset(pullback * along, MAX_STENCIL_STRETCH) * (radius / FOAM_DOMAIN_METERS);
	vec2 minor = bounded_foam_offset(pullback * vec2(-along.y, along.x), MAX_STENCIL_STRETCH) * (radius / FOAM_DOMAIN_METERS);
	vec3 center = foam_from_history(center_uv) * (1.0 - 2.0 * (along_weight + across_weight));
	vec3 parallel = foam_from_history(center_uv + major) + foam_from_history(center_uv - major);
	vec3 transverse = foam_from_history(center_uv + minor) + foam_from_history(center_uv - minor);
	return center + parallel * along_weight + transverse * across_weight;
}

vec2 along_rock(vec2 velocity, vec3 wall, float weight) {
	vec2 normal = wall.yz / max(length(wall.yz), 0.08);
	const float BACKWASH_MPS = 0.16;
	vec2 current = velocity + 0.28 * foam_drift_heading;
	return mix(velocity, current - normal * dot(current, normal) + BACKWASH_MPS * normal, weight);
}

float rock_micro_source(vec2 p, float current_y, float earlier_orbit_y, float d, float near_wall, float cell_m) {
	if (near_wall <= 0.0 || d < 0.0 || d >= 0.8 + 0.5 * cell_m) return 0.0;
	float previous_y = earlier_orbit_y + particle_wave_surface(p, previous_wave_clock).x;
	float rising_mps = (current_y - previous_y) / max(0.005, wave_clock - previous_wave_clock);
	float covered = clamp((0.80 + 0.5 * cell_m - d) / cell_m, 0.0, 1.0);
	return covered * near_wall * smoothstep(0.012, 0.22, rising_mps);
}

vec3 advected_foam(vec2 p, FoamSurface surface, float cell_m, vec3 wall, out float micro_source) {
	vec3 previous_orbit;
	vec2 ignored_gradient;
	mat2 previous_mapping;
	sample_swell_orbits_at(surface.source, surface.grid_span, previous_wave_clock, previous_orbit, ignored_gradient, previous_mapping);
	mat2 pullback = mat2(vec2(1.0, 0.0), vec2(0.0, 1.0));
	float concentration = 1.0;
	float area_now = determinant(surface.mapping);
	float area_before = determinant(previous_mapping);
	if (min(area_now, area_before) >= MIN_TRACKED_PARCEL_AREA) {
		// Measure offsets in the previous surface and conserve entrained bubbles as each parcel changes area.
		pullback = previous_mapping * inverse(surface.mapping);
		float change_limit = 1.0 + MAX_CONCENTRATION_RATE * step_seconds;
		concentration = clamp(area_before / area_now, 1.0 / change_limit, change_limit);
	}
	float near_wall = rock_lap_activity * smoothstep(-0.12, 0.10, wall.x) * (1.0 - smoothstep(0.35, ROCK_RIPPLE_REACH_M, wall.x));
	vec2 drift = along_rock(shoal_current(p), wall, near_wall) * step_seconds;
	micro_source = rock_micro_source(p, surface.displacement.y, previous_orbit.y, wall.x, near_wall, cell_m);
	vec2 orbital_delta = surface.source + previous_orbit.xz - p;
	vec2 normal = wall.yz / max(length(wall.yz), 0.08);
	orbital_delta -= normal * dot(normal, orbital_delta) * near_wall;
	vec2 previous_position = p + orbital_delta - bounded_foam_offset(pullback * drift, MAX_STENCIL_STRETCH * length(drift));
	vec2 along = principal_spread_axis(surface.mapping, normalize(foam_drift_heading));
	return progressive_blur(previous_position, pullback, along, cell_m) * concentration;
}

vec3 aeration_history(vec3 history, float breaking, float impact) {
	float bubbles = history.r * exp(-step_seconds * BUBBLE_DECAY_PER_SECOND);
	float film = history.g * exp(-step_seconds * FILM_DECAY_PER_SECOND) + (history.r - bubbles) * FILM_YIELD;
	float water_time = step_seconds * (1.0 - calm);
	float breaking_supply = 1.0 - exp(-water_time * BREAKER_SUPPLY_PER_SECOND * breaking);
	float shore_supply = 1.0 - exp(-water_time * IMPACT_SUPPLY_PER_SECOND * impact);
	float shore_film = history.b * exp(-step_seconds * SHORE_FILM_DECAY_PER_SECOND);
	return clamp(vec3(bubbles + (1.0 - bubbles) * breaking_supply, film,
			shore_film + (1.0 - shore_film) * shore_supply), vec3(0.0), vec3(1.0));
}

float sand_memory(float signed_depth, float rock, vec2 uv) {
	if (rock >= 0.75) return 0.0;
	float previous = textureLod(previous_foam, uv, 0.0).a;
	float wash = smoothstep(0.015, 0.16, signed_depth) * (1.0 - smoothstep(0.35, 0.85, signed_depth));
	float remaining = previous * exp(-step_seconds * SAND_DRAINAGE_PER_SECOND);
	return mix(remaining, 1.0, 1.0 - exp(-SAND_WETTING_PER_SECOND * wash * step_seconds * (1.0 - calm)));
}

float landed_whitewater(vec2 p, float column) {
	float plunge = plunging_water_fraction();
	if (plunge <= 0.0 || column <= 0.0 || column >= PLUNGE_LANDING_DEPTH_M.y) return 0.0;
	vec2 centered = (p - crest_front_domain.xy) * crest_front_domain.z;
	float edge = max(abs(centered.x), abs(centered.y));
	float surveyed = crest_front_domain.w * (1.0 - smoothstep(0.35, 0.49, edge));
	if (surveyed <= 0.0) return 0.0;
	float front = textureLod(crest_front_field, centered + 0.5, 0.0).g;
	return plunge * surveyed * front * (1.0 - smoothstep(PLUNGE_LANDING_DEPTH_M.x, PLUNGE_LANDING_DEPTH_M.y, column));
}

float surface_breaking(FoamSurface surface, float depth_m) {
	vec2 slope = ocean_world_gradient(surface.mapping, surface.gradient);
	float instability = swell_breaking_weight(surface.displacement.y, 1.0 - determinant(surface.mapping), slope, depth_m);
	return crest_front_breaking(surface.source, instability);
}

float returning_rock_foam(CoastContact hit) {
	if (hit.kind != COAST_WALL || hit.energy <= 0.0) return 0.0;
	float age = hit.age - mix(RETURN_FLIGHT_S.x, RETURN_FLIGHT_S.y, hit.energy);
	if (age <= 0.0 || age >= RETURN_DRAIN_S) return 0.0;
	vec2 tangent = vec2(-hit.outward.y, hit.outward.x);
	float across = dot(hit.offset, tangent), seaward = dot(hit.offset, hit.outward);
	float front = mix(RETURN_REACH_M.x, RETURN_REACH_M.y, hit.energy) * (1.0 - exp(-1.25 * age));
	float side = 1.0 - smoothstep(0.6, 2.7, abs(across));
	float distance_m = abs(seaward - front * mix(0.66, 1.0, side));
	float water = smoothstep(-0.2, 0.45, seaward) * (1.0 - smoothstep(4.0, 4.85, length(hit.offset)));
	float pulse = smoothstep(0.0, 0.30, age) * (1.0 - smoothstep(0.90, RETURN_DRAIN_S, age));
	return hit.energy * water * side * pulse * (1.0 - smoothstep(0.25, 1.20, distance_m));
}

void fragment() {
	vec2 p = (UV - 0.5) * FOAM_DOMAIN_METERS;
	float coast = surveyed_shore_distance(p);
	vec4 bed = coastal_bed_sample(p);
	vec2 barrier = tide_pool_barrier(p);
	float mean_y = mix(u_WaveEnvelope, u_TideLevel + offshore_rise_m * bed.b, tide_wave_at_source(p));
	float depth_m = mix(BED_DEPTH_RANGE_M.x, BED_DEPTH_RANGE_M.y, bed.r) + mean_y;
	vec3 history = vec3(0.0);
	float sand = 0.0;
	// The sounding saturates on high ground. The coastline mask disambiguates those dry inland cells.
	bool connected = barrier.g <= 0.0 || u_WaveEnvelope > barrier.r;
	if (connected && (depth_m > BED_DEPTH_RANGE_M.x + 0.02 || coast > WET_MARGIN_METERS.x)) {
		FoamSurface surface = foam_surface_at(p);
		float breaking = surface_breaking(surface, depth_m);
		float wet = smoothstep(0.0, 0.40, depth_m + surface.displacement.y);
		float column = mean_y - bed.a + surface.displacement.y;
		sand = sand_memory(column, bed.g, UV);
		CoastContact strike = coast_impact(p, wave_clock);
		float impact = strike.isolated_rock ? islet_breaker(strike, shore_wave_heading, 0.0) : coast_foam_supply(strike);
		impact = max(impact, returning_rock_foam(strike));
		vec3 wall = rock_section(p, mean_y + surface.displacement.y);
		float source;
		vec3 previous = advected_foam(p, surface, SCREEN_PIXEL_SIZE.x * FOAM_DOMAIN_METERS, wall, source);
		float spill = spilling_shore_crest(surface.local_crest_m, column, bed.g);
		float landed = landed_whitewater(p, column);
		history = aeration_history(previous, max(max(breaking, landed), 0.30 * source), max(max(impact, spill), 0.42 * source)) * wet;
	}
	// Half floats retain more precision near zero, so old deposits can drain all the way out.
	COLOR = vec4(history, sand);
}
