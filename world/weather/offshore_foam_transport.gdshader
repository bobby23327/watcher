shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/foam_surface.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"
#include "res://world/weather/offshore_foam_advection.gdshaderinc"
#include "res://world/weather/offshore_foam_band_response.gdshaderinc"

uniform vec4 previous_domain = vec4(0.0);
uniform sampler2D coarse_previous_foam : hint_default_black, repeat_disable, filter_linear;
uniform vec4 coarse_previous_domain = vec4(0.0);
uniform vec4 offshore_foam_domain = vec4(0.0);
uniform bool track_contact_orbits = false;
uniform bool separate_band_history = false;

const float FILM_DECAY_PER_SECOND = 0.88;
const float FILM_SUPPLY_PER_SECOND = 2.2;

float advected_film(vec2 p, vec2 parcel, vec2 texel) {
	vec2 margin = 0.5 * texel;
	vec2 drift = shoal_current(p) * step_seconds;
	vec2 back;
	if (offshore_previous_uv(p, parcel, drift, margin, previous_foam, previous_domain, back))
		return textureLod(previous_foam, back, 0.0).r;
	// Newly exposed fine texels inherit the same parcel from the coarser field at the previous time.
	if (offshore_previous_uv(p, parcel, drift, margin, coarse_previous_foam, coarse_previous_domain, back))
		return textureLod(coarse_previous_foam, back, 0.0).r;
	return 0.0;
}

float breaking_band_source(FoamSurface surface, float cell_m) {
	// Squaring area makes a folding band visible even where another band stretches the combined surface.
	vec2 slope = ocean_world_gradient(surface.mapping, surface.gradient);
	float back_slope = dot(slope, normalize(ocean_wind)) / max(wave_scale, 0.001);
	float facing = 1.0 - smoothstep(TRAILING_SLOPE_RANGE.x, TRAILING_SLOPE_RANGE.y, back_slope);
	vec4 birth = offshore_band_births(surface.band_compression, facing, cell_m);
	return max(max(birth.x, birth.y), max(birth.z, birth.w));
}

void fragment() {
	vec2 p = offshore_foam_domain.xy + (UV - 0.5) / offshore_foam_domain.z;
	float depth_m = coastal_bed_depth_m(p) + u_TideLevel;
	float deep = smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, depth_m / shoreline_extent);
	COLOR = vec4(0.0);
	if (deep > 0.0) {
		vec2 grid_orbit;
		FoamSurface surface = foam_surface_at(p, grid_orbit);
		float cell_m = SCREEN_PIXEL_SIZE.x / offshore_foam_domain.z;
		float birth = surface_breaking(surface, depth_m);
		if (!separate_band_history) birth = max(birth, breaking_band_source(surface, cell_m));
		float erosion = offshore_erosion(surface.source, cell_m);
		birth *= deep * (1.0 - anomaly) * mix(0.78, 1.0, erosion);
		float supply = FILM_SUPPLY_PER_SECOND * birth;
		float loss = FILM_DECAY_PER_SECOND * mix(0.83, 1.17, erosion);
		float film = integrate_offshore_film(advected_film(p, surface.source, SCREEN_PIXEL_SIZE), supply, loss);
		COLOR = vec4(film, grid_orbit, birth);
	} else if (track_contact_orbits) {
		vec3 orbit;
		vec2 gradient;
		mat2 mapping;
		sample_swell_orbits_at(p, swell_grid_span_at(p), wave_clock, orbit, gradient, mapping);
		COLOR = vec4(0.0, orbit.xz, 0.0);
	}
}
