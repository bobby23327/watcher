shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/foam_surface.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"
#include "res://world/weather/offshore_foam_advection.gdshaderinc"
#include "res://world/weather/offshore_foam_sources.gdshaderinc"

uniform vec4 previous_domain = vec4(0.0);
uniform sampler2D coarse_previous_foam : hint_default_black, repeat_disable, filter_linear;
uniform vec4 coarse_previous_domain = vec4(0.0);
uniform vec4 offshore_foam_domain = vec4(0.0);
uniform bool track_contact_orbits = false;
uniform bool separate_band_history = false;

const float FILM_DECAY_PER_SECOND = 0.88;
const float PLUNGING_FILM_DECAY_PER_SECOND = 0.24;
const float FILM_SUPPLY_PER_SECOND = 2.2;
const float PLUNGING_FILM_SUPPLY_PER_SECOND = 3.4;
const float LEE_FILM_DECAY_PER_SECOND = 1.2;
const vec2 PLUNGING_WAVE_SCALE_RANGE = vec2(1.30, 2.50);
const float WIND_SKIN_DRIFT_MPS = 0.62;
const float STRETCH_DIFFUSION_CELLS = 0.95;
const float STRETCH_DIFFUSION_PER_SECOND = 2.2;
const float MAX_STRETCH_DIFFUSION_WEIGHT = 0.24;

float bubble_plume_turbulence() {
	// Deeply plunged air in energetic seas resurfaces slowly, sustaining trailing foam rivers.
	// When anomaly reaches 1 (dead calm or source-free decay checks), plume persistence vanishes cleanly.
	return (1.0 - anomaly) * smoothstep(PLUNGING_WAVE_SCALE_RANGE.x, PLUNGING_WAVE_SCALE_RANGE.y, wave_scale);
}

float sample_stretched_film(sampler2D field, vec2 uv, vec2 margin, vec2 step_uv, float weight) {
	float center = textureLod(field, uv, 0.0).r;
	if (weight <= 0.0) return center;
	vec2 ahead = clamp(uv + step_uv, margin, 1.0 - margin);
	vec2 behind = clamp(uv - step_uv, margin, 1.0 - margin);
	float wings = 0.5 * (textureLod(field, ahead, 0.0).r + textureLod(field, behind, 0.0).r);
	return mix(center, wings, weight);
}

float advected_film(vec2 p, vec2 parcel, vec2 texel, float cell_m, float turbulence) {
	vec2 margin = 0.5 * texel;
	if (previous_domain.w <= 0.0 && coarse_previous_domain.w <= 0.0) return 0.0;
	vec2 wind = normalize(ocean_wind);
	vec2 drift = (shoal_current(p) + wind * (WIND_SKIN_DRIFT_MPS * turbulence)) * step_seconds;
	float weight = min(MAX_STRETCH_DIFFUSION_WEIGHT, STRETCH_DIFFUSION_PER_SECOND * step_seconds * turbulence);
	vec2 step_m = wind * (STRETCH_DIFFUSION_CELLS * cell_m);
	vec2 back;
	if (offshore_previous_uv(p, parcel, drift, margin, previous_foam, previous_domain, back))
		return sample_stretched_film(previous_foam, back, margin, step_m * previous_domain.z, weight);
	// Newly exposed fine texels inherit the same parcel from the coarser field at the previous time.
	if (offshore_previous_uv(p, parcel, drift, margin, coarse_previous_foam, coarse_previous_domain, back))
		return sample_stretched_film(coarse_previous_foam, back, margin, step_m * coarse_previous_domain.z, weight);
	return 0.0;
}

float breaking_band_source(FoamSurface surface, float cell_m) {
	// Squaring area makes a folding band visible even where another band stretches the combined surface.
	vec4 birth = offshore_parcel_births(surface.source, surface.band_compression, surface.hill, surface.mapping, surface.gradient, cell_m);
	return max(max(birth.x, birth.y), max(birth.z, birth.w));
}

void fragment() {
	vec2 p = offshore_foam_domain.xy + (UV - 0.5) / offshore_foam_domain.z;
	float depth_m = coastal_bed_depth_m(p) + u_TideLevel;
	vec4 shelter = voyage_obstacle_at(p);
	float keep = voyage_offshore_foam_keep(shelter);
	COLOR = vec4(0.0);
	if (keep > 0.0 && offshore_breaking_coverage(depth_m) > 0.0) {
		vec2 grid_orbit;
		FoamSurface surface = foam_surface_at(p, 0.0, grid_orbit);
		float deep = offshore_breaking_coverage(depth_m + surface.hill.x);
		float cell_m = SCREEN_PIXEL_SIZE.x / offshore_foam_domain.z;
		float birth = surface_breaking(surface, depth_m);
		if (!separate_band_history) birth = max(birth, breaking_band_source(surface, cell_m));
		float erosion = offshore_erosion(surface.source, cell_m);
		float turbulence = bubble_plume_turbulence();
		birth *= keep * deep * (1.0 - anomaly) * mix(0.78, 1.0, erosion);
		float supply = mix(FILM_SUPPLY_PER_SECOND, PLUNGING_FILM_SUPPLY_PER_SECOND, turbulence) * birth;
		float decay = mix(FILM_DECAY_PER_SECOND, PLUNGING_FILM_DECAY_PER_SECOND, turbulence);
		float loss = decay * mix(0.83, 1.17, erosion) + LEE_FILM_DECAY_PER_SECOND * shelter.r;
		float advected = advected_film(p, surface.source, SCREEN_PIXEL_SIZE, cell_m, turbulence);
		COLOR = vec4(integrate_offshore_film(advected, supply, loss), grid_orbit, birth);
	} else if (track_contact_orbits) {
		vec3 orbit;
		vec2 gradient;
		mat2 mapping;
		sample_swell_orbits_at(p, swell_grid_span_at(p), wave_clock, orbit, gradient, mapping);
		COLOR = vec4(0.0, orbit.xz, 0.0);
	}
}
