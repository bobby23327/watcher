shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/crest_breaking_surface.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"
#include "res://world/weather/offshore_foam_advection.gdshaderinc"
#include "res://world/weather/offshore_foam_sources.gdshaderinc"

uniform vec4 band_domain = vec4(0.0);
uniform vec4 previous_domain = vec4(0.0);

vec4 previous_band_films(vec2 parcel, vec2 point, mat2 mapping, vec2 margin) {
	if (previous_domain.w <= 0.0 || !offshore_history_contains(offshore_history_uv(parcel, previous_domain), margin))
		return vec4(0.0);
	// The field is stored on water parcels. Carrier-wave orbits are implicit, and only the current crosses parcel addresses.
	vec2 current = shoal_current(point) * step_seconds;
	if (!offshore_history_connected(point, point - current)) return vec4(0.0);
	vec2 drift = ocean_parcel_step(mapping, current);
	vec2 uv = offshore_history_uv(parcel - drift, previous_domain);
	return offshore_history_contains(uv, margin) ? textureLod(previous_foam, uv, 0.0) : vec4(0.0);
}

void fragment() {
	vec2 parcel = band_domain.xy + (UV - 0.5) / band_domain.z;
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	vec4 compression;
	vec3 short_form;
	vec4 hill;
	sample_hill_swell_orbits(parcel, swell_grid_span_at(parcel), wave_clock, displacement, gradient, mapping, compression, short_form, hill);
	vec2 point = parcel + displacement.xz;
	float depth_m = coastal_bed_depth_m(point) + tide_mean_height(parcel, point) + hill.x;
	float deep = offshore_breaking_coverage(depth_m) * voyage_offshore_foam_keep(voyage_obstacle_at(point));
	COLOR = vec4(0.0);
	if (deep > 0.0) {
		float cell_m = SCREEN_PIXEL_SIZE.x / band_domain.z;
		float erosion = offshore_erosion(parcel, cell_m);
		vec4 birth = offshore_parcel_births(parcel, compression, hill, mapping, gradient, cell_m);
		birth *= deep * (1.0 - anomaly) * mix(0.78, 1.0, erosion);
		vec4 history = previous_band_films(parcel, point, mapping, SCREEN_PIXEL_SIZE * 0.5);
		COLOR = offshore_band_step(history, birth, erosion, step_seconds);
	}
}
