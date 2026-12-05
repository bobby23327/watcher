shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/foam_surface.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"
#include "res://world/weather/water_contact_volume.gdshaderinc"
#include "res://world/weather/offshore_foam_advection.gdshaderinc"

uniform sampler2D near_orbits : hint_default_black, repeat_disable, filter_linear;
uniform sampler2D far_orbits : hint_default_black, repeat_disable, filter_linear;
uniform sampler2D previous_near_orbits : hint_default_black, repeat_disable, filter_linear;
uniform sampler2D previous_far_orbits : hint_default_black, repeat_disable, filter_linear;
uniform vec4 near_domain = vec4(0.0);
uniform vec4 far_domain = vec4(0.0);
uniform vec4 previous_near_domain = vec4(0.0);
uniform vec4 previous_far_domain = vec4(0.0);

const float CONTACT_LOSS_PER_SECOND = 1.4;
const float CONTACT_SUPPLY_PER_SECOND = 4.2;

vec2 contact_parcel(vec2 p, sampler2D orbits, vec4 domain) {
	// Both forward orbital maps are already rendered for this tick. Only occupied hull footprints need a full height query.
	vec2 parcel = p;
	for (int i = 0; i < 3; i++) parcel = p - textureLod(orbits, offshore_history_uv(parcel, domain), 0.0).gb;
	return parcel;
}

float contact_source(vec2 p) {
	if (!volume_contact_footprint(p)) return 0.0;
	vec2 grid_orbit;
	FoamSurface surface = foam_surface_at(p, grid_orbit);
	float water_y = tide_mean_height(surface.source, p) + surface.displacement.y;
	float wet = smoothstep(0.04, 0.30, water_y - coastal_bed_sample(p).a);
	return wet * (1.0 - anomaly) * volume_contact_foam(p, water_y);
}

float previous_contact(vec2 p, vec2 parcel, vec2 margin, bool fine) {
	if (!has_previous_foam || (previous_far_domain.w <= 0.0 && (!fine || previous_near_domain.w <= 0.0))) return 0.0;
	vec2 drift = shoal_current(p) * step_seconds;
	vec2 back;
	if (fine && offshore_previous_uv(p, parcel, drift, margin, previous_near_orbits, previous_near_domain, back))
		return textureLod(previous_foam, back, 0.0).r;
	if (offshore_previous_uv(p, parcel, drift, margin, previous_far_orbits, previous_far_domain, back))
		return textureLod(previous_foam, back, 0.0).g;
	return 0.0;
}

float contact_film(vec2 uv, vec2 texel, sampler2D orbits, vec4 domain, bool fine) {
	if (domain.w <= 0.0) return 0.0;
	vec2 p = domain.xy + (uv - 0.5) / domain.z;
	vec2 parcel = contact_parcel(p, orbits, domain);
	float old = previous_contact(p, parcel, 0.5 * texel, fine);
	float supply = CONTACT_SUPPLY_PER_SECOND * contact_source(p);
	if (old <= 0.0 && supply <= 0.0) return 0.0;
	float erosion = offshore_erosion(parcel, texel.x / domain.z);
	return integrate_offshore_film(old, supply, CONTACT_LOSS_PER_SECOND * mix(0.85, 1.15, erosion));
}

void fragment() {
	float near_film = contact_film(UV, SCREEN_PIXEL_SIZE, near_orbits, near_domain, true);
	float far_film = contact_film(UV, SCREEN_PIXEL_SIZE, far_orbits, far_domain, false);
	COLOR = vec4(near_film, far_film, 0.0, 1.0);
}
