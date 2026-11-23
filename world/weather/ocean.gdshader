shader_type spatial;
render_mode cull_disabled, depth_draw_always, diffuse_burley, specular_schlick_ggx;

#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/submersion/coastal_optics.gdshaderinc"
#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/foam_transport_sampling.gdshaderinc"
#include "res://world/weather/contact_foam.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"

#include "res://world/lighting/reflections/planar_water.gdshaderinc"
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap_anisotropic;
uniform float whitecap_strength : hint_range(0.0,2.0) = 1.0;
uniform float anomaly : hint_range(0.0,1.0) = 0.0;
varying vec3 water_position;
varying vec2 swell_gradient;
varying vec2 orbital_sweep;
varying vec4 inverse_surface_map;
varying float crest_height;
varying float crest_compression;

const vec3 DEEP_WATER_SCATTER = vec3(0.012, 0.066, 0.087);
const vec3 ENTRAINED_AIR_TINT = vec3(0.082, 0.21, 0.22);
const vec3 SPILLING_FOAM_TINT = vec3(0.55, 0.62, 0.63);
const float SHORT_WAVE_TILE_M = 9.5;
const float RIPPLE_TILE_M = 2.7;
const vec2 PACKET_DRIFT_MPS = vec2(1.76, 0.83);
const vec2 BUBBLE_UV_PER_M = vec2(0.47, 0.29);
const float BUBBLE_SLOPE_BASELINE_M = 0.09;
const vec2 FAIR_STORM_BUBBLE_RELIEF_M = vec2(0.009, 0.015);
const vec2 FAIR_STORM_ROLL_FREQUENCY = vec2(1.0, 0.68);

struct Whitewater {
	vec2 bubble_slope;
	float entrained_air;
	float surface_foam;
};

void vertex() {
	vec2 source = swell_grid_point(VERTEX.xz);
	float span = swell_grid_span(max(abs(VERTEX.x), abs(VERTEX.z)));
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	sample_fft_orbits(source, span, wave_clock, orbital_steepness, displacement, gradient, mapping);
	apply_local_surface(source, span, wave_clock, mapping, displacement, gradient);
	water_position = vec3(source.x, 0.0, source.y) + displacement;
	orbital_sweep = displacement.xz;
	mat2 to_world_slope = mat2(ocean_world_gradient(mapping, vec2(1, 0)), ocean_world_gradient(mapping, vec2(0, 1)));
	swell_gradient = to_world_slope * gradient;
	inverse_surface_map = vec4(to_world_slope[0], to_world_slope[1]);
	crest_compression = 1.0 - determinant(mapping);
	crest_height = displacement.y / max(0.001, wave_scale);
	VERTEX = water_position;
	NORMAL = normalize(vec3(-swell_gradient.x, 1.0, -swell_gradient.y));
}

mat2 wind_frame(vec2 direction) {
	return mat2(direction, vec2(-direction.y, direction.x));
}

vec2 capillary_slope(vec2 parcel, mat2 wind, float gust, float distance_m) {
	mat2 crosswind = wind * wind_frame(vec2(0.883, 0.469));
	vec2 chop_uv = transpose(wind) * parcel;
	vec2 ripple_uv = transpose(crosswind) * parcel;
	chop_uv.x += 1.8 * gust - wave_clock * PACKET_DRIFT_MPS.x;
	ripple_uv.x -= wave_clock * PACKET_DRIFT_MPS.y;
	vec2 chop = texture(wind_sea_detail, chop_uv / SHORT_WAVE_TILE_M).rg - 0.5;
	vec2 ripples = texture(wind_sea_detail, ripple_uv / RIPPLE_TILE_M + vec2(gust, 0.27)).rg - 0.5;
	float fine = 1.0 - smoothstep(18.0, 90.0, distance_m);
	float medium = 1.0 - smoothstep(70.0, 290.0, distance_m);
	vec2 slope = wind * chop * medium + crosswind * ripples * (0.47 * fine);
	mat2 to_world = mat2(inverse_surface_map.xy, inverse_surface_map.zw);
	return to_world * slope * mix(0.83, 1.24, squall) * mix(0.62, 1.23, gust) * mix(1.0, 0.014, anomaly);
}

vec2 bubble_relief(vec2 uv, float center) {
	vec2 span = BUBBLE_SLOPE_BASELINE_M * BUBBLE_UV_PER_M;
	float east = texture(wind_sea_detail, uv + vec2(span.x, 0.0)).b;
	float north = texture(wind_sea_detail, uv + vec2(0.0, span.y)).b;
	return (vec2(east, north) - center) * mix(FAIR_STORM_BUBBLE_RELIEF_M.x, FAIR_STORM_BUBBLE_RELIEF_M.y, squall) / BUBBLE_SLOPE_BASELINE_M;
}

Whitewater breaking_water(vec2 p, vec2 parcel_axes, float coast, WaterContact contact) {
	float breaker = swell_breaking_weight(water_position.y, crest_compression, swell_gradient, coast);
	float eddy = texture(breakup, parcel_axes * vec2(0.079, 0.039)).r;
	vec2 roll = parcel_axes * vec2(0.26, 0.13) * mix(FAIR_STORM_ROLL_FREQUENCY.x, FAIR_STORM_ROLL_FREQUENCY.y, squall);
	roll += vec2(eddy * 0.56, -eddy * 0.31);
	float froth = texture(breakup, roll).r;
	vec2 pore_uv = parcel_axes * BUBBLE_UV_PER_M + vec2(eddy, froth) * 0.22;
	float pores = texture(wind_sea_detail, pore_uv).b;
	// Thick air entrainment follows the overturning front. Light travels through the spent bubbles behind it.
	float plume = smoothstep(0.37, 0.64, froth + 0.64 * (eddy - 0.5) + 0.14 * (pores - 0.5));
	float strands = texture(breakup, parcel_axes * vec2(0.35, 0.72) + vec2(froth, eddy) * 0.76).r;
	float spill = smoothstep(0.12, 0.98, breaker) * mix(0.08, 0.98, plume) * mix(0.42, 1.0, strands) * mix(0.78, 1.0, pores);
	vec2 history = transported_foam(p);
	float wake = clamp(0.49 * history.r + 0.68 * history.g, 0.0, 1.0);
	vec2 wash = contact_foam_weights(contact, p, orbital_sweep, wave_clock, squall, eddy, froth, pores);
	Whitewater water;
	water.entrained_air = clamp((0.22 * breaker + wake) * whitecap_strength + wash.y, 0.0, 1.0) * (1.0 - anomaly);
	water.surface_foam = clamp((spill + 0.24 * wake * mix(0.4, 1.0, pores)) * whitecap_strength + wash.x, 0.0, 1.0) * (1.0 - anomaly);
	water.bubble_slope = bubble_relief(pore_uv, pores) * water.surface_foam;
	return water;
}

vec3 water_color(vec2 p, float coast, Whitewater whitewater) {
	float shelf = 1.0-smoothstep(-4.0,17.0,coast);
	vec3 deep = mix(DEEP_WATER_SCATTER, vec3(0.006,0.030,0.043), squall);
	vec3 tidal = mix(deep, vec3(0.021,0.100,0.104), shelf * 0.66);
	float interference = 0.5+0.5*sin(length(p*0.065)+texture(breakup,p*0.018).r*4.0);
	vec3 oil = mix(vec3(0.006,0.014,0.022),vec3(0.032,0.016,0.055),interference);
	tidal = mix(tidal, ENTRAINED_AIR_TINT, whitewater.entrained_air);
	return mix(mix(tidal, oil, anomaly), SPILLING_FOAM_TINT, whitewater.surface_foam);
}

vec3 ripple_normal(mat2 wind, vec2 parcel, float gust, float view_range, Whitewater whitewater) {
	mat2 parcel_to_world = mat2(inverse_surface_map.xy, inverse_surface_map.zw);
	vec2 slope = swell_gradient + parcel_to_world * (wind * whitewater.bubble_slope) + capillary_slope(parcel, wind, gust, view_range) * (1.0 - 0.24 * whitewater.surface_foam);
	return normalize(vec3(-slope.x,1.0,-slope.y));
}

void apply_water_mirror(vec3 sightline, vec3 world_normal, float roughness, float foam,
		inout vec3 color, out vec3 reflected_light, out vec4 sky_radiance) {
	vec4 mirror = water_mirror(sightline, world_normal, 0.0, roughness);
	float reflected = mirror.a * (1.0 - foam);
	float fresnel = 1.0 - sea_surface_transmission(clamp(dot(world_normal, -sightline), 0.0, 1.0));
	sky_radiance = vec4(vec3(0.0), reflected);
	reflected_light = mirror.rgb * (fresnel * reflected);
	color *= 1.0 - fresnel * reflected;
}

void fragment() {
	vec2 p = water_position.xz;
	float view_range = length(CAMERA_POSITION_WORLD - water_position);
	vec3 geometric_normal = normalize(vec3(-swell_gradient.x, 1.0, -swell_gradient.y));
	WaterContact contact = sample_water_contact(SCREEN_UV, VERTEX, water_position, geometric_normal, INV_PROJECTION_MATRIX, VIEW_MATRIX);
	float coast = basalt_shoal_distance(p);
	mat2 wind = wind_frame(normalize(ocean_wind));
	vec2 parcel = p - orbital_sweep;
	vec2 axes = transpose(wind) * parcel;
	float gust = texture(breakup, axes * vec2(0.014, 0.009) - vec2(wave_clock * 0.011, 0.0)).r;
	Whitewater whitewater = breaking_water(p, axes, coast, contact);
	float foam = whitewater.surface_foam;
	vec3 world_normal = ripple_normal(wind, parcel, gust, view_range, whitewater);
	NORMAL = normalize((VIEW_MATRIX*vec4(world_normal,0.0)).xyz);
	ALBEDO = water_color(p, coast, whitewater);
	ROUGHNESS = mix(mix(0.14 + gust * 0.22 + 0.03 * squall,0.065,anomaly),0.62,foam);
	METALLIC = 0.0;
	SPECULAR = sqrt(SEA_NORMAL_INCIDENCE_REFLECTANCE / 0.16);
	vec3 sightline = normalize(water_position - CAMERA_POSITION_WORLD);
	apply_water_mirror(sightline, world_normal, ROUGHNESS, foam, ALBEDO, EMISSION, RADIANCE);
	EMISSION += sea_subsurface_radiance(geometric_normal, -sightline, crest_height, crest_compression, vec2(whitewater.entrained_air, foam), anomaly);
	float transmission = exp(-contact.view_depth*(1.8+0.72*squall))*0.36*(1.0-foam);
	ALPHA = 1.0-transmission;
	float distant_water = 0.22 * smoothstep(300.0, 1100.0, view_range);
	ALBEDO *= 1.0 - distant_water;
	EMISSION = mix(EMISSION, horizon_light(sightline, squall, anomaly), distant_water);
	if (!FRONT_FACING) shade_submerged_surface(world_normal, sightline, p, wave_clock, squall, ALBEDO, EMISSION, RADIANCE, ALPHA);
}
