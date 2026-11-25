shader_type spatial;
render_mode cull_disabled, depth_draw_always, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/sea_sky_reflection.gdshaderinc"
#include "res://world/weather/submersion/coastal_optics.gdshaderinc"
#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/foam_transport_sampling.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"
#include "res://world/weather/contact_foam.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"
#include "res://world/weather/sea_cloud_light.gdshaderinc"
#include "res://world/weather/wind_sea_face.gdshaderinc"
#include "res://world/weather/flow_sampling.gdshaderinc"

#include "res://world/lighting/reflections/planar_water.gdshaderinc"
uniform float whitecap_strength : hint_range(0.0,2.0) = 1.0;
uniform float anomaly : hint_range(0.0,1.0) = 0.0;
uniform float sea_mirror_height = 0.0;
uniform vec4 ripple_headings = vec4(0.8105, -0.5858, 0.8105, -0.5858);
uniform float ripple_blend = 1.0;
uniform float ripple_gain = 1.0;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
instance uniform vec4 split_eye = vec4(0.0);
instance uniform vec4 split_depths = vec4(0.0);
varying vec3 water_position;
varying vec2 swell_gradient;
varying vec2 surface_gradient;
varying vec2 orbital_sweep;
varying vec2 foam_drift;
varying vec4 inverse_surface_map;
varying float crest_height;
varying float crest_compression;
varying vec2 ripple_exposure;

const vec3 DEEP_WATER_SCATTER = vec3(0.010, 0.052, 0.071);
const vec3 ENTRAINED_AIR_TINT = vec3(0.062, 0.195, 0.175);
const vec3 SPILLING_FOAM_TINT = vec3(0.64, 0.68, 0.66);
const vec2 FOAM_WEB_UV_PER_M = vec2(0.139, 0.201);
const float FOAM_GRAIN_SCALE = 3.71;
const float DRAINAGE_CYCLE_S = 3.7;
const float MAX_DETAIL_SLOPE_GAIN = 1.7;

struct FoamPattern {
	float eddy;
	float froth;
	float web;
	float grains;
	float film_web;
	float fine_web;
};

struct Whitewater {
	float entrained_air;
	float surface_foam;
};

void vertex() {
	vec2 source = swell_grid_point(VERTEX.xz);
	float exposure = local_wind_exposure(source, ripple_headings.zw);
	ripple_exposure = vec2(ripple_blend < 1.0 ? local_wind_exposure(source, ripple_headings.xy) : exposure, exposure);
	float span = swell_grid_span(max(abs(VERTEX.x), abs(VERTEX.z)));
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	sample_swell_surface(source, span, displacement, gradient, mapping);
	water_position = vec3(source.x, 0.0, source.y) + displacement;
	vec3 offshore = offshore_surface(water_position.xz);
	water_position.y += offshore.x;
	orbital_sweep = displacement.xz;
	foam_drift = transpose(wind_frame(normalize(ocean_wind))) * shoal_current(water_position.xz);
	mat2 to_world_slope = mat2(ocean_world_gradient(mapping, vec2(1, 0)), ocean_world_gradient(mapping, vec2(0, 1)));
	swell_gradient = to_world_slope * gradient;
	surface_gradient = swell_gradient + offshore.yz;
	inverse_surface_map = vec4(to_world_slope[0], to_world_slope[1]);
	crest_compression = 1.0 - determinant(mapping);
	crest_height = displacement.y / max(0.001, wave_scale);
	VERTEX = water_position;
	NORMAL = normalize(vec3(-surface_gradient.x, 1.0, -surface_gradient.y));
}

float drifting_film(vec2 uv) {
	vec2 drift = foam_drift * FOAM_WEB_UV_PER_M * DRAINAGE_CYCLE_S;
	return sample_flowing_detail(wind_sea_detail, uv, drift, wave_clock / DRAINAGE_CYCLE_S).b;
}

FoamPattern foam_pattern(vec2 axes) {
	FoamPattern pat;
	pat.eddy = texture(breakup, axes * vec2(0.075, 0.042)).r;
	vec2 roll = axes * vec2(0.16, 0.27) + vec2(0.64, -0.39) * pat.eddy;
	pat.froth = texture(breakup, roll).r;
	vec2 web_uv = axes * FOAM_WEB_UV_PER_M + vec2(pat.eddy, pat.froth) * vec2(0.16, 0.065);
	pat.web = texture(wind_sea_detail, web_uv).b;
	vec4 grain = texture(wind_sea_detail, wind_frame(vec2(0.80, 0.60)) * web_uv * FOAM_GRAIN_SCALE);
	pat.grains = clamp(0.48 + 2.7 * (grain.r - 0.5) + 0.42 * (grain.b - 0.5), 0.0, 1.0);
	pat.fine_web = grain.b;
	pat.film_web = drifting_film(web_uv);
	return pat;
}

float retained_lace(FoamPattern pat, float coverage) {
	float wall = max(pat.film_web, pat.fine_web * (0.48 + 0.35 * pat.eddy));
	float threshold = mix(1.08, -0.18, coverage);
	float filter_width = clamp(0.5 * fwidth(wall), 0.045, 0.20);
	float strands = smoothstep(threshold - filter_width, threshold + filter_width, wall);
	return strands * smoothstep(0.025, 0.18, coverage) * (0.63 + 0.37 * pat.grains);
}

Whitewater breaking_water(vec2 p, float depth_m, WaterContact contact) {
	float instability = swell_breaking_weight(crest_height * max(0.001, wave_scale), crest_compression, swell_gradient, depth_m);
	float breaker = crest_front_breaking(p - orbital_sweep, instability);
	FoamPattern pat = foam_pattern(transpose(wind_frame(normalize(ocean_wind))) * (p - orbital_sweep));
	vec3 history = foam_history_at(p);
	float turbulence = 0.60 * pat.eddy + 0.40 * pat.froth;
	float fresh = smoothstep(0.16, 0.92, breaker);
	float sheet = smoothstep(0.65, 1.03, turbulence + 0.31 * fresh + 0.09 * (pat.web - 0.5)) * fresh;
	float film = clamp(0.38 * history.r + 1.10 * history.g, 0.0, 1.0);
	float lace = (0.40 * pat.web * fresh + 0.78 * pat.film_web * film) * (0.15 + 0.85 * pat.grains);
	lace *= smoothstep(0.30, 0.67, turbulence);
	lace = max(lace, retained_lace(pat, history.b));
	float cover = sheet * (0.45 + 0.55 * pat.grains) + (1.0 - sheet) * lace;
	vec2 wash = contact_foam_weights(contact, p, orbital_sweep, wave_clock, squall, pat.eddy, pat.froth, pat.grains);
	wash *= smoothstep(0.02, 0.32, history.b);
	Whitewater water;
	water.entrained_air = clamp((0.17 * breaker + 0.54 * history.r + 0.52 * history.g) * whitecap_strength + wash.y, 0.0, 1.0) * (1.0 - anomaly);
	water.surface_foam = clamp(cover * whitecap_strength + wash.x, 0.0, 1.0) * (1.0 - anomaly);
	return water;
}

vec3 wind_ruffled_normal(vec2 fine_slope, float foam) {
	mat2 parcel_to_world = mat2(inverse_surface_map.xy, inverse_surface_map.zw);
	vec2 mapped = parcel_to_world * fine_slope;
	// Unresolved folding of a spilling crest cannot amplify metre-scale ripples without limit.
	mapped *= min(1.0, MAX_DETAIL_SLOPE_GAIN * length(fine_slope) / max(length(mapped), 0.0001));
	vec2 slope = surface_gradient + mapped * (1.0 - 0.72 * foam);
	return normalize(vec3(-slope.x, 1.0, -slope.y));
}

vec3 water_color(vec2 p, vec2 sounding, Whitewater whitewater) {
	float thickness = max(0.0, sounding.x + water_position.y);
	float shelf = seabed_shoaling_weight(thickness);
	vec3 deep = mix(DEEP_WATER_SCATTER, vec3(0.006,0.030,0.043), squall);
	vec3 tidal = mix(deep, vec3(0.021,0.100,0.104), shelf * 0.66);
	vec3 bottom = mix(vec3(0.21,0.225,0.14), vec3(0.040,0.082,0.078), sounding.y);
	tidal += bottom * exp(-SEA_EXTINCTION_PER_M * (2.0 * thickness)) * shelf;
	tidal = mix(tidal, ENTRAINED_AIR_TINT, whitewater.entrained_air);
	if (anomaly > 0.0) {
		float interference = 0.5 + 0.5 * sin(length(p * 0.065) + texture(breakup, p * 0.018).r * 4.0);
		vec3 oil = mix(vec3(0.006, 0.014, 0.022), vec3(0.032, 0.016, 0.055), interference);
		tidal = mix(tidal, oil, anomaly);
	}
	return mix(tidal, SPILLING_FOAM_TINT, whitewater.surface_foam);
}

WindFace local_ripple_face(vec2 parcel, vec2 heading, float exposure) {
	mat2 wind = wind_frame(heading);
	vec2 axes = transpose(wind) * parcel;
	float gust = texture(breakup, wind_gust_uv(axes, wave_clock)).r;
	WindFace face = sample_wind_face(axes, wave_clock, gust, squall, anomaly);
	float gain = ripple_gain * exposure;
	face.slope = wind * face.slope * gain;
	face.roughness = mix(0.065, face.roughness, min(gain, 1.0));
	return face;
}

vec3 sea_face_normal(float foam, out float roughness) {
	vec2 parcel = water_position.xz - orbital_sweep;
	if (anomaly >= 1.0) {
		roughness = 0.065;
		return normalize(vec3(-surface_gradient.x, 1.0, -surface_gradient.y));
	}
	WindFace face = WindFace(vec2(0.0), 0.065);
	if (ripple_gain > 0.0) {
		face = local_ripple_face(parcel, ripple_headings.zw, ripple_exposure.y);
		if (ripple_blend < 1.0) {
			WindFace old = local_ripple_face(parcel, ripple_headings.xy, ripple_exposure.x);
			face.slope = mix(old.slope, face.slope, ripple_blend);
			face.roughness = mix(old.roughness, face.roughness, ripple_blend);
		}
	}
	// The FFT normals are vertex-filtered. Integrate their remaining variation over the pixel into the GGX lobe.
	vec2 gx = dFdx(surface_gradient), gy = dFdy(surface_gradient);
	float variance = (dot(gx, gx) + dot(gy, gy)) / 12.0;
	roughness = mix(sqrt(sqrt(min(1.0, pow(face.roughness, 4.0) + 0.60 * variance))), 0.76, foam);
	return wind_ruffled_normal(face.slope, foam);
}

vec4 reflected_wave_face(vec3 ray, vec3 normal_ws, float roughness, float foam) {
	float elevation = reflect(ray, normal_ws).y;
	float crest = sea_thin_crest(crest_height, crest_compression);
	float wave_horizon = mix(0.10 + 0.07 * squall, -0.035, crest);
	float spread = 0.16 + roughness * roughness;
	float occluded = 1.0 - smoothstep(wave_horizon - spread, wave_horizon + spread, elevation);
	vec3 nearby_water = DEEP_WATER_SCATTER * sea_scatter_irradiance.a;
	return vec4(nearby_water, 0.62 * occluded * (1.0 - foam) * (1.0 - anomaly));
}

void blend_planar_water(vec3 ray, vec3 normal_ws, float roughness, float foam,
		inout vec4 environment_light, inout vec3 emission, inout vec3 base_color, inout float metallic) {
	vec4 mirror = water_mirror(ray, normal_ws, sea_mirror_height, roughness);
	float capture = mirror.a * (1.0 - foam);
	if (capture <= 0.0) return;
	float fresnel = 1.0 - sea_surface_transmission(clamp(dot(normal_ws, -ray), 0.0, 1.0));
	// Preserve the neighbouring wave's occlusion outside the portion covered by the mirror.
	float wave_weight = environment_light.a * (1.0 - capture);
	float override_weight = wave_weight + capture;
	environment_light = vec4(environment_light.rgb * (wave_weight / override_weight), override_weight);
	emission += mirror.rgb * (fresnel * capture);
	base_color *= 1.0 - fresnel * capture;
	metallic *= 1.0 - capture;
}

vec3 open_sea_fill(vec3 view_ray, vec3 normal_ws, vec4 reflected, vec3 pigment, float foam, float roughness) {
	// The ocean crosses the cliff GI volume. A single sky evaluation keeps its boundary out of the water.
	vec3 sky_ray = reflect(view_ray, normal_ws);
	float skylight = 0.5 + 0.5 * normal_ws.y;
	float fresnel = 1.0 - sea_surface_transmission(dot(normal_ws, -view_ray));
	vec3 sky = sea_sky_radiance(sky_ray, roughness, squall, anomaly);
	vec3 reflected_light = mix(sky, reflected.rgb, reflected.a);
	return pigment * sea_sky_fill * skylight + reflected_light * fresnel * (1.0 - foam) * (1.0 - 0.55 * roughness);
}

void blend_sea_horizon(vec3 ray, float range_m, inout vec3 albedo, inout vec3 emission) {
	float haze = 0.22 * smoothstep(300.0, 1100.0, range_m);
	albedo *= 1.0 - haze;
	emission = mix(emission, horizon_light(ray, squall, anomaly), haze);
}

float surface_opacity(float path_m, float incidence, float range_m, float foam) {
	float transmission = 0.36 * exp(-path_m * (1.8 + 0.72 * squall));
	const vec2 BED_DETAIL_RANGE_M = vec2(5.0, 14.0);
	if (range_m < BED_DETAIL_RANGE_M.y && squall < 1.0 && anomaly < 1.0) {
		float clear = (1.0 - smoothstep(BED_DETAIL_RANGE_M.x, BED_DETAIL_RANGE_M.y, range_m)) * (1.0 - squall) * (1.0 - anomaly);
		float clear_transmission = sea_surface_transmission(incidence) * exp(-SEA_EXTINCTION_PER_M.g * path_m);
		transmission = mix(transmission, clear_transmission, clear);
	}
	return 1.0 - transmission * (1.0 - foam);
}

void shade_open_surface(vec3 ray, vec3 normal_ws, vec3 geometric_normal, vec2 sounding, Whitewater whitewater,
		float roughness, float range_m, inout vec3 albedo, inout vec3 emission, inout float metallic) {
	float foam = whitewater.surface_foam;
	albedo = water_color(water_position.xz, sounding, whitewater);
	vec4 reflection = reflected_wave_face(ray, normal_ws, roughness, foam);
	blend_planar_water(ray, normal_ws, roughness, foam, reflection, emission, albedo, metallic);
	emission += open_sea_fill(ray, normal_ws, reflection, albedo, foam, roughness);
	emission += sea_subsurface_radiance(geometric_normal, -ray, crest_height, crest_compression,
			vec2(whitewater.entrained_air, foam), anomaly, sea_sun_visibility);
	blend_sea_horizon(ray, range_m, albedo, emission);
}

bool hidden_at_waterline(vec3 eye, vec2 uv, bool front) {
	// At the clip plane a wet ray first sees the underside, and an air ray first sees the upper face.
	if (split_eye.w <= 0.0 || distance(split_eye.xyz, eye) >= 0.001) return false;
	float depth = mix(mix(split_depths.x, split_depths.y, uv.x), mix(split_depths.z, split_depths.w, uv.x), uv.y);
	return (depth > 0.0) == front;
}

Whitewater sample_upper_face(vec2 uv, vec3 view_position, vec3 geometric_normal, float bed_depth,
		mat4 inverse_projection, mat4 view, out float path_m) {
	WaterContact contact = sample_water_contact(uv, view_position, water_position, geometric_normal, inverse_projection, view);
	path_m = contact.water_path_m;
	if (anomaly >= 1.0) return Whitewater(0.0, 0.0);
	float mean_height = water_position.y - crest_height * max(0.001, wave_scale);
	return breaking_water(water_position.xz, bed_depth + mean_height, contact);
}

void fragment() {
	if (hidden_at_waterline(CAMERA_POSITION_WORLD, SCREEN_UV, FRONT_FACING)) discard;
	vec2 p = water_position.xz;
	vec3 sightline = normalize(water_position - CAMERA_POSITION_WORLD);
	float view_range = length(water_position - CAMERA_POSITION_WORLD);
	vec3 geometric_normal = normalize(vec3(-surface_gradient.x, 1.0, -surface_gradient.y));
	vec2 sounding = coastal_sounding(p);
	Whitewater whitewater = Whitewater(0.0, 0.0);
	float water_path_m = 0.0;
	if (FRONT_FACING)
		whitewater = sample_upper_face(SCREEN_UV, VERTEX, geometric_normal, sounding.x, INV_PROJECTION_MATRIX, VIEW_MATRIX, water_path_m);
	float roughness;
	float foam = whitewater.surface_foam;
	vec3 world_normal = sea_face_normal(foam, roughness);
	NORMAL = normalize((VIEW_MATRIX*vec4(world_normal,0.0)).xyz);
	ROUGHNESS = roughness;
	METALLIC = anomaly * 0.185 * (1.0 - foam);
	SPECULAR = sqrt(SEA_NORMAL_INCIDENCE_REFLECTANCE / 0.16);
	sea_sun_visibility = sea_cloud_transmission(water_position);
	if (FRONT_FACING) {
		shade_open_surface(sightline, world_normal, geometric_normal, sounding, whitewater, roughness, view_range, ALBEDO, EMISSION, METALLIC);
		ALPHA = surface_opacity(water_path_m, dot(-sightline, world_normal), view_range, foam);
	} else {
		shade_submerged_surface(world_normal, sightline, p, wave_clock, squall,
				vec2(sounding.x + water_position.y, sounding.y), sea_scatter_irradiance.a, ALBEDO, EMISSION, ALPHA);
		EMISSION += ALBEDO * sea_sky_fill;
	}
}
