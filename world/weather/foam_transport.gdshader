shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/foam_transport_domain.gdshaderinc"
#include "res://world/weather/ocean_surface.gdshaderinc"

uniform sampler2D previous_foam : hint_default_black, repeat_disable, filter_linear;
uniform sampler2D shore_impact_wash : hint_default_black, repeat_disable, filter_linear;
uniform float step_seconds = 0.0;
uniform float previous_wave_clock = 0.0;
uniform float calm = 0.0;

const float BUBBLE_DECAY_PER_SECOND = 2.65;
const float FILM_DECAY_PER_SECOND = 0.57;
const float REBOUND_BUBBLE_SUPPLY = 1.65;
const float FILM_YIELD = 0.27;
const float BREAKER_SUPPLY_PER_SECOND = 3.2;
const vec2 CURRENT_SPEED_METERS_PER_SECOND = vec2(0.96, 2.05);
const vec2 EDDY_CENTER_METERS = vec2(36.0, 14.0);
const float EDDY_WANDER_METERS = 4.0;
const float EDDY_WANDER_FREQUENCY = 0.11;
const float EDDY_SPIN_PER_SECOND = 0.18;
const float EDDY_RADIUS_SQUARED = 210.0;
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
};

vec2 bounded_foam_offset(vec2 delta, float limit) {
	return delta * min(1.0, limit / max(length(delta), 0.00001));
}

FoamSurface foam_surface_at(vec2 p) {
	FoamSurface surface;
	surface.source = p;
	for (int i = 0; i < SURFACE_INVERSE_STEPS; i++) {
		surface.grid_span = swell_grid_span_at(surface.source);
		sample_swell_orbits_at(surface.source, surface.grid_span, wave_clock, surface.displacement, surface.gradient, surface.mapping);
		vec2 residual = surface.source + surface.displacement.xz - p;
		if (i == SURFACE_INVERSE_STEPS - 1 || dot(residual, residual) < PARCEL_TOLERANCE_METERS * PARCEL_TOLERANCE_METERS) {
			break;
		}
		surface.source -= ocean_parcel_step(surface.mapping, residual);
	}
	apply_local_surface(surface.source, surface.grid_span, wave_clock, surface.mapping, surface.displacement, surface.gradient);
	return surface;
}

vec2 lee_eddy(vec2 p, vec2 wind, float flank) {
	vec2 crosswind = vec2(-wind.y, wind.x);
	float drift = EDDY_WANDER_METERS * sin(wave_clock * EDDY_WANDER_FREQUENCY + flank);
	vec2 center = wind * (EDDY_CENTER_METERS.x + drift) + crosswind * (EDDY_CENTER_METERS.y * flank);
	vec2 offset = p - center;
	return flank * vec2(-offset.y, offset.x) * EDDY_SPIN_PER_SECOND * exp(-dot(offset, offset) / EDDY_RADIUS_SQUARED);
}

vec2 shoal_current(vec2 p) {
	vec2 wind = normalize(ocean_wind);
	vec2 ellipse = p / SHOAL_RADII_METERS;
	float radius_sq = max(1.0, dot(ellipse, ellipse));
	vec2 radial = ellipse * inversesqrt(radius_sq);
	vec2 incoming = wind / SHOAL_RADII_METERS;
	// The potential-flow cylinder diverts transport around both sides of the basalt shoal.
	vec2 deflected = incoming + (incoming - 2.0 * radial * dot(incoming, radial)) / radius_sq;
	vec2 wake = lee_eddy(p, wind, -1.0) + lee_eddy(p, wind, 1.0);
	float speed = mix(CURRENT_SPEED_METERS_PER_SECOND.x, CURRENT_SPEED_METERS_PER_SECOND.y, squall);
	return (deflected * SHOAL_RADII_METERS + wake) * speed;
}

vec2 foam_from_history(vec2 uv) {
	float in_bounds = float(all(equal(uv, clamp(uv, vec2(0.0), vec2(1.0)))));
	return texture(previous_foam, uv).rg * in_bounds;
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

vec2 progressive_blur(vec2 origin, mat2 pullback, vec2 along, float cell_m) {
	vec2 film = vec2(mix(FILM_ALONG_M2PS.x, FILM_ALONG_M2PS.y, squall), mix(FILM_ACROSS_M2PS.x, FILM_ACROSS_M2PS.y, squall));
	// Enlarging the stencil on a long frame keeps every diffusion weight positive.
	float radius = max(cell_m, sqrt(2.0 * (film.x + film.y) * step_seconds / MAX_DIFFUSED_FRACTION));
	vec2 along_weight = vec2(BUBBLE_DIFFUSIVITY_M2PS.x, film.x) * (step_seconds / (radius * radius));
	vec2 across_weight = vec2(BUBBLE_DIFFUSIVITY_M2PS.y, film.y) * (step_seconds / (radius * radius));
	vec2 center_uv = foam_field_uv(origin);
	vec2 major = bounded_foam_offset(pullback * along, MAX_STENCIL_STRETCH) * (radius / FOAM_DOMAIN_METERS);
	vec2 minor = bounded_foam_offset(pullback * vec2(-along.y, along.x), MAX_STENCIL_STRETCH) * (radius / FOAM_DOMAIN_METERS);
	vec2 center = foam_from_history(center_uv) * (1.0 - 2.0 * (along_weight + across_weight));
	vec2 parallel = foam_from_history(center_uv + major) + foam_from_history(center_uv - major);
	vec2 transverse = foam_from_history(center_uv + minor) + foam_from_history(center_uv - minor);
	return center + parallel * along_weight + transverse * across_weight;
}

vec2 advected_bubbles(vec2 p, FoamSurface surface, float cell_m) {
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
	vec2 drift = shoal_current(p) * step_seconds;
	vec2 previous_position = surface.source + previous_orbit.xz - bounded_foam_offset(pullback * drift, MAX_STENCIL_STRETCH * length(drift));
	vec2 along = principal_spread_axis(surface.mapping, normalize(ocean_wind));
	return progressive_blur(previous_position, pullback, along, cell_m) * concentration;
}

vec2 aeration_history(vec2 history, float breaking) {
	float bubbles = history.r * exp(-step_seconds * BUBBLE_DECAY_PER_SECOND);
	float film = history.g * exp(-step_seconds * FILM_DECAY_PER_SECOND) + (history.r - bubbles) * FILM_YIELD;
	float emission = 1.0 - exp(-step_seconds * BREAKER_SUPPLY_PER_SECOND * breaking * (1.0 - calm));
	return clamp(vec2(bubbles + (1.0 - bubbles) * emission, film), vec2(0.0), vec2(1.0));
}

void fragment() {
	vec2 p = (UV - 0.5) * FOAM_DOMAIN_METERS;
	float coast = basalt_shoal_distance(p);
	vec2 history = vec2(0.0);
	if (coast > WET_MARGIN_METERS.x) {
		FoamSurface surface = foam_surface_at(p);
		vec2 world_gradient = ocean_world_gradient(surface.mapping, surface.gradient);
		float breaking = swell_breaking_weight(surface.displacement.y, 1.0 - determinant(surface.mapping), world_gradient, coast);
		float wet = smoothstep(WET_MARGIN_METERS.x, WET_MARGIN_METERS.y, coast);
		float impact = REBOUND_BUBBLE_SUPPLY * texture(shore_impact_wash, UV).r;
		vec2 previous = advected_bubbles(p, surface, SCREEN_PIXEL_SIZE.x * FOAM_DOMAIN_METERS);
		history = aeration_history(previous, breaking + impact) * wet;
	}
	COLOR = vec4(history, 0.0, 1.0);
}
