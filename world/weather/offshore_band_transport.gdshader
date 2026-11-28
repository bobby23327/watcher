shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"
#include "res://world/weather/offshore_foam_advection.gdshaderinc"
#include "res://world/weather/offshore_foam_band_response.gdshaderinc"

uniform vec4 band_domain = vec4(0.0);
uniform vec4 previous_domain = vec4(0.0);

vec4 previous_band_films(vec2 parcel, vec2 point, mat2 mapping, vec2 margin) {
	if (previous_domain.w <= 0.0 || !offshore_history_contains(offshore_history_uv(parcel, previous_domain), margin))
		return vec4(0.0);
	// The field is stored on water parcels. Carrier-wave orbits are implicit, and only the current crosses parcel addresses.
	vec2 drift = ocean_parcel_step(mapping, shoal_current(point) * step_seconds);
	vec2 uv = offshore_history_uv(parcel - drift, previous_domain);
	return offshore_history_contains(uv, margin) ? textureLod(previous_foam, uv, 0.0) : vec4(0.0);
}

void fragment() {
	vec2 parcel = band_domain.xy + (UV - 0.5) / band_domain.z;
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	vec4 compression;
	sample_swell_orbits_banded_at(parcel, swell_grid_span_at(parcel), wave_clock, displacement, gradient, mapping, compression);
	vec2 point = parcel + displacement.xz;
	float depth_m = coastal_bed_depth_m(point) + tide_mean_height(parcel, point);
	float deep = smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, depth_m / shoreline_extent);
	COLOR = vec4(0.0);
	if (deep > 0.0) {
		float back_slope = dot(ocean_world_gradient(mapping, gradient), normalize(ocean_wind)) / max(wave_scale, 0.001);
		float facing = 1.0 - smoothstep(TRAILING_SLOPE_RANGE.x, TRAILING_SLOPE_RANGE.y, back_slope);
		float cell_m = SCREEN_PIXEL_SIZE.x / band_domain.z;
		float erosion = offshore_erosion(parcel, cell_m);
		vec4 birth = offshore_band_births(compression, facing, cell_m) * deep * (1.0 - anomaly) * mix(0.78, 1.0, erosion);
		vec4 history = previous_band_films(parcel, point, mapping, SCREEN_PIXEL_SIZE * 0.5);
		COLOR = offshore_band_step(history, birth, erosion, step_seconds);
	}
}
