shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/foam_surface.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"

uniform sampler2D previous_foam : hint_default_transparent, repeat_disable, filter_linear;
uniform vec4 previous_domain = vec4(0.0);
uniform vec4 offshore_foam_domain = vec4(0.0);
uniform float step_seconds = 0.0;
uniform float anomaly = 0.0;

const float FILM_DECAY_PER_SECOND = 0.88;
const float FILM_SUPPLY_PER_SECOND = 2.2;

vec2 history_uv(vec2 p) {
	return (p - previous_domain.xy) * previous_domain.z + 0.5;
}

bool within_history(vec2 uv, vec2 margin) {
	return all(greaterThanEqual(uv, margin)) && all(lessThanEqual(uv, 1.0 - margin));
}

float advected_film(vec2 p, vec2 parcel, vec2 texel) {
	vec2 margin = 0.5 * texel;
	vec2 parcel_uv = history_uv(parcel);
	if (previous_domain.w == 0.0 || !within_history(history_uv(p), margin) || !within_history(parcel_uv, margin)) return 0.0;
	// G/B store the forward orbit at each undisplaced grid address, even after the FFT has advanced to another pair.
	vec2 earlier_orbit = textureLod(previous_foam, parcel_uv, 0.0).gb;
	vec2 back = history_uv(parcel + earlier_orbit - shoal_current(p) * step_seconds);
	return within_history(back, margin) ? textureLod(previous_foam, back, 0.0).r : 0.0;
}

void fragment() {
	vec2 p = offshore_foam_domain.xy + (UV - 0.5) / offshore_foam_domain.z;
	float depth_m = coastal_bed_depth_m(p) + u_TideLevel;
	float deep = smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, depth_m / shoreline_extent);
	COLOR = vec4(0.0);
	if (deep > 0.0) {
		vec2 grid_orbit;
		FoamSurface surface = foam_surface_at(p, grid_orbit);
		float birth = deep * (1.0 - anomaly) * surface_breaking(surface, depth_m);
		float supply = FILM_SUPPLY_PER_SECOND * birth;
		float rate = FILM_DECAY_PER_SECOND + supply;
		float old = advected_film(p, surface.source, SCREEN_PIXEL_SIZE);
		float film = mix(supply / rate, old, exp(-rate * step_seconds));
		COLOR = vec4(film, grid_orbit, birth);
	}
}
