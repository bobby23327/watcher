shader_type spatial;
render_mode cull_disabled, depth_draw_always, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/atmosphere/maritime_far_sea.gdshaderinc"
#include "res://world/weather/atmosphere/maritime_visibility.gdshaderinc"
#include "res://world/weather/sea_sky_reflection.gdshaderinc"
#include "res://world/voyage/obstacles/surface/voyage_structure_reflection.gdshaderinc"
#include "res://world/weather/sky_diffuse_irradiance.gdshaderinc"
#define FFT_RESOLVED_SURFACE
#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/ocean_tiles.gdshaderinc"
#include "res://world/weather/ocean_grid_visibility.gdshaderinc"
#include "res://world/weather/sea_slope_variation.gdshaderinc"
#include "res://world/weather/launch_waterline.gdshaderinc"
#include "res://world/weather/launch_wake.gdshaderinc"
#include "res://world/weather/sea_sky_occlusion.gdshaderinc"
#include "res://world/weather/foam_transport_sampling.gdshaderinc"
#include "res://world/weather/shoal_current.gdshaderinc"
#include "res://world/weather/contact_foam.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"
#include "res://world/weather/submersion/coastal_optics.gdshaderinc"
#define AERATED_FOAM_LIGHT
#define LOCAL_WATER_SCATTER
varying vec4 world_surface_and_sky;
#define world_surface world_surface_and_sky.xyz
#define wave_sky_visibility world_surface_and_sky.w
#include "res://world/weather/launch_water_lighting.gdshaderinc"
#include "res://world/weather/sea_cloud_light.gdshaderinc"
#include "res://world/weather/sea_rain_impact.gdshaderinc"
#include "res://world/weather/wind_sea_face.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_swash.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_return.gdshaderinc"
#include "res://world/lighthouse/offshore_profile.gdshaderinc"
uniform vec4 beacon_lens = vec4(0.0);
uniform vec4 beacon_axis = vec4(0.0);
uniform vec4 beacon_radiance = vec4(0.0);
uniform float whitecap_strength : hint_range(0.0,2.0) = 1.0;
uniform float anomaly : hint_range(0.0,1.0) = 0.0;
uniform vec4 ripple_headings = vec4(0.8105, -0.5858, 0.8105, -0.5858);
uniform float ripple_blend = 1.0;
uniform float ripple_gain = 1.0;
uniform float sea_wind_speed_mps = FULL_RIPPLE_WIND_MPS;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
instance uniform vec4 split_eye = vec4(0.0);
instance uniform vec4 split_depths = vec4(0.0);
varying vec4 water_position_and_sun;
#define water_position water_position_and_sun.xyz
#define wave_sun_visibility water_position_and_sun.w
varying vec4 mesh_slopes;
varying vec4 mesh_inverse_map;
varying vec4 mesh_crests;
varying vec4 mesh_short; // Short-band slope and height, followed by the combined crest curvature.
varying vec4 hill_projection;
varying vec4 face_wave; // Short-band slope, normalized crest height and crest compression.

#define short_wave_slope face_wave.xy
#define shaded_crest_height face_wave.z
#define crest_compression face_wave.w
#define crest_height mesh_crests.x
#define local_crest_m mesh_crests.y
#define crossed_ridge_air mesh_crests.w
varying vec4 mesh_orbit;
#define orbital_sweep mesh_orbit.xy
varying vec4 hill_orbit_response;
varying vec4 drift_and_exposure;
#define foam_drift drift_and_exposure.xy
#define ripple_exposure drift_and_exposure.zw
varying vec4 inverse_surface_map;
varying vec4 offshore_slope_amplitudes;
varying vec4 hill_face;
#include "res://world/weather/hills/ocean_hill_mesh_tangents.gdshaderinc"
#include "res://world/weather/shore_impact/rock_lapping.gdshaderinc"

const vec3 SURVEYED_SAND_ALBEDO = vec3(0.21, 0.225, 0.14);
const vec3 SURVEYED_ROCK_ALBEDO = vec3(0.040, 0.082, 0.078);
const float SURVEYED_BED_SUN_GAIN = 0.24;
const vec3 FOAM_STRAND_ALBEDO = vec3(0.86, 0.89, 0.92);
const vec3 SUBMERGED_FOAM_ALBEDO = vec3(0.42, 0.47, 0.51);
const float RESIDUAL_BUBBLE_DEPTH_M = 0.085;
const float SUBMERGED_MIN_FOOTPRINT_TEXELS = 4.0;
const float THIN_FILM_COVERAGE = 0.22;
const vec2 BACKWASH_DILUTION_DEPTH_M = vec2(0.32, 1.55);
const vec2 THIN_FILM_THRESHOLD = vec2(1.16, 0.30);
const float AIR_TO_WATER_IOR = 1.0 / 1.333;
const vec2 PRIMARY_WEB_DRIFT_MPS = vec2(0.105, -0.024);
const vec2 FINE_WEB_DRIFT_MPS = vec2(0.23, 0.063);
const float FOAM_SHADOW_STEP_M = 0.042;
const vec2 FOAM_WEB_UV_PER_M = vec2(0.139, 0.201);
const float FOAM_GRAIN_SCALE = 3.71;
const float DRAINAGE_CYCLE_S = 3.7;
const vec2 FRESH_FOAM_BREAKING_RANGE = vec2(0.16, 0.92);
const vec2 WHITECAP_FILTER_RANGE_M = vec2(65.0, 125.0);
const vec2 WHITECAP_FILTER_FOOTPRINT_M = vec2(0.35, 1.2);
// The fitted curve preserves the mean coverage of the resolved noise, web and grain textures.
const vec3 WHITECAP_MEAN_COEFFICIENTS = vec3(0.12184, 0.04280, 0.42729);
const vec3 CORE_MEAN_COEFFICIENTS = vec3(0.00041, -0.01008, 0.57240);
const float BREAKER_FOOTPRINT_OFFSET = 0.28867513;
const float MIN_VISIBLE_FOAM_FILM = 0.001;
const vec2 SHORE_CONTACT_FOAM_RANGE = vec2(0.02, 0.32);
const float PLUNGING_SHOULDER_AERATION = 0.46;
const vec2 WET_FOAM_RANGE_M = vec2(12.0, 28.0);
const vec2 WET_FOAM_COVERAGE_RANGE = vec2(0.22, 0.65);
const float WET_FOAM_REFLECTANCE_FRACTION = 0.68;
const float THICK_FOAM_ROUGHNESS = 0.76;
const vec4 CREST_CURVATURE_BAND_WEIGHT = vec4(1.0, 1.0, 0.50, 0.12);
// Preserve crisp short-wave chop and ripples across wave flanks so swells do not read as smooth clay.
const vec4 OPTICAL_FAIR_BAND_SLOPE = vec4(1.0, 0.98, 0.80, 0.48);
const vec4 OPTICAL_SQUALL_BAND_SLOPE = vec4(1.0, 1.0, 0.96, 0.72);
const vec2 OPTICAL_SHORT_MESH_BAND_WEIGHTS = vec2(0.72, 0.28);
const float MIN_GRAZING_NORMAL_COSINE = 0.05;
const float MIN_REFLECTION_SKY_Y = 0.004;
#include "res://world/weather/offshore_fft_optics.gdshaderinc"
#include "res://world/weather/wavelet_ink.gdshaderinc"

#include "res://world/weather/ocean_refraction.gdshaderinc"
#include "res://world/weather/offshore_foam_film.gdshaderinc"
uniform sampler2D whitecap_breakup : repeat_enable, filter_linear_mipmap_anisotropic;
#include "res://world/voyage/obstacles/surface/voyage_structure_contact.gdshaderinc"
#include "res://world/weather/whirlpool/whirlpool_optics.gdshaderinc"
#include "res://world/weather/rogue_wave/rogue_wave_optics.gdshaderinc"
#include "res://world/weather/ring_wave/ring_wave_optics.gdshaderinc"
#include "res://world/weather/bioluminescence_optics.gdshaderinc"

struct RetainedFoam {
	float wall;
	float fine_wall;
	float grains;
	float turbulence;
	float submerged;
};

struct FoamPattern {
	float eddy;
	float froth;
	float web;
	float grains;
	RetainedFoam film;
	float sun_occlusion;
};

struct Whitewater {
	float entrained_air;
	float surface_foam;
	float aerated_core;
	float submerged_foam;
	float sun_occlusion;
};

float crossed_ridge_scatter(mat2 mapping) {
	if (cross_sea_primary.w <= 0.0) return 0.0;
	vec2 a = normalize(cross_sea_primary.xy);
	vec2 b = normalize(cross_sea_secondary.xy);
	// Total area compression picks out intersections. Directional compression also follows each transmitted ridge.
	float compression = 1.0 - min(dot(a, mapping * a), dot(b, mapping * b));
	const vec2 RIDGE_COMPRESSION = vec2(0.034, 0.092);
	return smoothstep(RIDGE_COMPRESSION.x, RIDGE_COMPRESSION.y, compression) * smoothstep(0.0, 0.6, cross_sea_primary.w);
}

float projected_ridge_scatter() {
	if (cross_sea_primary.w <= 0.0 || !hill_surface_active
			|| (hill_projection.z == 0.0 && all(equal(hill_orbit_response, vec4(0.0))))) return crossed_ridge_air;
	mat2 inverse_map = mat2(inverse_surface_map.xy, inverse_surface_map.zw);
	return abs(determinant(inverse_map)) < 0.0001 ? crossed_ridge_air : crossed_ridge_scatter(transpose(inverse(inverse_map)));
}

float offshore_swell_transmission(vec2 parcel) {
	vec2 uv = (parcel - swell_shelter_domain.xy) * swell_shelter_domain.zw;
	if (swell_shelter_domain.z <= 0.0 || any(notEqual(uv, clamp(uv, vec2(0.0), vec2(1.0))))) return 1.0;
	return swell_transmission(uv);
}

#include "res://world/weather/sea_wave_lighting.gdshaderinc"

vec4 offshore_mesh_amplitudes(vec2 parcel, float span) {
	if (anomaly >= 1.0 || hill_macro_only()) return vec4(0.0);
	vec4 original = span * fft_peak_wavenumbers();
	float frequency = hill_fft_frequency();
	vec4 phase = original * vec4(1.0, vec3(frequency));
	vec4 missing = smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, phase);
	if (frequency != 1.0) missing = mix(smoothstep(FFT_LOD_PHASE_STEP.x, FFT_LOD_PHASE_STEP.y, original),
			missing, hill_wave_control_mask(parcel).x);
	vec4 amplitude = missing * fft_band_gains();
	if (amplitude.x > 0.0) amplitude.x *= offshore_swell_transmission(parcel);
	return amplitude;
}

vec2 vertex_ripple_exposure(vec2 source) {
	float exposure = local_wind_exposure(source, ripple_headings.zw);
	return vec2(ripple_blend < 1.0 ? local_wind_exposure(source, ripple_headings.xy) : exposure, exposure);
}

vec3 vertex_height_and_mean_slope(vec3 displaced, float attenuation) {
	vec3 surface = tide_mean_surface(displaced.xz, attenuation);
	surface.x += displaced.y;
	float wall_d = rock_section(displaced.xz, surface.x).x;
	surface.x += attenuation * rock_climb(displaced.xz, wall_d, wave_clock);
	return surface;
}

struct OceanVertex {
	vec4 position_and_drop;
	vec4 slopes;
	vec4 inverse_map;
	vec4 crests;
	vec4 short_form;
	vec4 hill_projection;
	vec4 orbit;
	vec4 orbit_response;
	vec4 drift_exposure;
	vec4 slope_amplitudes;
	vec4 hill;
	vec2 wave_light;
};

float ocean_vertex_drop(vec2 displaced) {
	if (!maritime_far_sea_enabled) return 0.0;
	return 1000.0 * maritime_sea_drop_km(length(displaced - voyage_grid_center) * 0.001);
}

OceanVertex sample_ocean_vertex(vec2 source, float span, float orbit_pitch) {
	vec3 displacement;
	vec2 gradient;
	vec3 short_form;
	vec4 band_curvature;
	mat2 mapping;
	vec4 hill;
	vec3 projection;
	vec2 raw_orbit;
	mat2 unrestricted_mapping;
	float whirlpool_height;
	mat2 orbit_response;
	float attenuation = sample_mesh_hill_orbits(source, span, orbit_pitch, wave_clock, displacement,
			gradient, mapping, short_form, hill, projection, band_curvature, raw_orbit, unrestricted_mapping,
			whirlpool_height, orbit_response);
	vec2 wave_light = sea_wave_lighting(source, displacement.y - whirlpool_height - short_form.z,
			attenuation * projection.z, span, band_curvature.xy, hill);
	vec2 spectral_gradient = gradient;
	float local_crest = apply_local_surface(source, attenuation, wave_clock, mapping, displacement, gradient);
	vec3 position = vec3(source.x, 0.0, source.y) + displacement;
	vec3 offshore = vertex_height_and_mean_slope(position, attenuation);
	position.y = offshore.x;
	vec2 drift = transpose(wind_frame(normalize(foam_drift_heading))) * shoal_current(position.xz);
	mat2 to_world_slope = mat2(ocean_world_gradient(mapping, vec2(1, 0)), ocean_world_gradient(mapping, vec2(0, 1)));
	vec4 slopes = vec4(to_world_slope * (gradient - hill.yz), to_world_slope * gradient + offshore.yz);
	vec4 crests = vec4((displacement.y - whirlpool_height - hill.x) / max(0.001, wave_scale), local_crest,
			1.0 - determinant(unrestricted_mapping), crossed_ridge_scatter(unrestricted_mapping));
	return OceanVertex(vec4(position, ocean_vertex_drop(position.xz)), slopes, vec4(to_world_slope[0], to_world_slope[1]),
			crests, vec4(to_world_slope * short_form.xy, short_form.z, dot(band_curvature, CREST_CURVATURE_BAND_WEIGHT)),
			vec4(to_world_slope * (gradient - spectral_gradient) + offshore.yz, projection.xy),
			vec4(displacement.xz, raw_orbit), vec4(orbit_response[0], orbit_response[1]),
			vec4(drift, vertex_ripple_exposure(source)),
			offshore_mesh_amplitudes(source, span) * projection.z, hill, wave_light);
}

OceanVertex mix_ocean_vertex(OceanVertex a, OceanVertex b, float weight) {
	return OceanVertex(mix(a.position_and_drop, b.position_and_drop, weight), mix(a.slopes, b.slopes, weight),
			mix(a.inverse_map, b.inverse_map, weight), mix(a.crests, b.crests, weight), mix(a.short_form, b.short_form, weight),
			mix(a.hill_projection, b.hill_projection, weight), mix(a.orbit, b.orbit, weight),
			mix(a.orbit_response, b.orbit_response, weight),
			mix(a.drift_exposure, b.drift_exposure, weight), mix(a.slope_amplitudes, b.slope_amplitudes, weight),
			mix(a.hill, b.hill, weight), mix(a.wave_light, b.wave_light, weight));
}

OceanVertex resolve_ocean_vertex(OceanTileVertex tile, bool tiled) {
	// All support points are chart vertices. The midpoints of the parent's edges reproduce
	// exactly its two triangles at a tile switch, including orbital travel and shading.
	int count = ocean_tile_sample_count(tile);
	OceanVertex value;
	for (int i = 0; i < count; i++) {
		vec4 point = ocean_tile_sample_at(tile, i, count);
		float limit_pitch = tiled ? ocean_tile_orbit_pitch(point.z) : 0.0;
		OceanVertex sample = sample_ocean_vertex(point.xy, point.z, limit_pitch);
		if (i == 0) value = sample;
		else value = mix_ocean_vertex(value, sample, point.w);
	}
	return value;
}

void vertex() {
	bool tiled = INSTANCE_CUSTOM.w >= 1.0;
	mat4 local_to_clip = PROJECTION_MATRIX * MODELVIEW_MATRIX;
	OceanTileVertex tile;
	bool skip;
	if (tiled) {
		tile = ocean_tile_vertex(VERTEX.xz, INSTANCE_CUSTOM);
		skip = ocean_surface_outside_view(tile.source, tile.span * (tile.blend > 0.0 ? 2.0 : 1.0), local_to_clip);
	} else {
		tile = OceanTileVertex(swell_grid_source(VERTEX.xz), vec2(0.0), vec2(0.0),
				swell_grid_span(max(abs(VERTEX.x), abs(VERTEX.z))), 0.0, false);
		skip = ocean_grid_outside_view(VERTEX.xz, tile.source, local_to_clip);
	}
	if (skip) {
		VERTEX = vec3(tile.source.x, u_TideLevel - ocean_vertex_drop(tile.source), tile.source.y);
		hill_face = vec4(0.0);
		hill_orbit_response = vec4(0.0);
		wave_sun_visibility = 1.0;
		wave_sky_visibility = 1.0;
	} else {
		OceanVertex surface = resolve_ocean_vertex(tile, tiled);
		water_position_and_sun = vec4(surface.position_and_drop.xyz, surface.wave_light.x);
		wave_sky_visibility = surface.wave_light.y;
		mesh_slopes = surface.slopes;
		mesh_inverse_map = surface.inverse_map;
		mesh_crests = surface.crests;
		mesh_short = surface.short_form;
		hill_projection = surface.hill_projection;
		mesh_orbit = surface.orbit;
		hill_orbit_response = surface.orbit_response;
		drift_and_exposure = surface.drift_exposure;
		offshore_slope_amplitudes = surface.slope_amplitudes;
		hill_face = surface.hill;
		VERTEX = water_position - vec3(0.0, surface.position_and_drop.w, 0.0);
		NORMAL = normalize(vec3(-mesh_slopes.z, 1.0, -mesh_slopes.w));
	}
	world_surface = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

float drifting_film(vec2 uv, mat2 uv_grad, vec2 travel, mat2 travel_grad) {
	vec2 phase = fract(vec2(wave_clock / DRAINAGE_CYCLE_S) + vec2(0.0, 0.5));
	mat2 first_grad = uv_grad - phase.x * travel_grad;
	mat2 second_grad = uv_grad - phase.y * travel_grad;
	float first = textureGrad(wind_sea_detail, uv - phase.x * travel, first_grad[0], first_grad[1]).b;
	float second = textureGrad(wind_sea_detail, uv - phase.y * travel + vec2(0.37, 0.61), second_grad[0], second_grad[1]).b;
	return mix(second, first, 1.0 - abs(2.0 * phase.x - 1.0));
}

struct FoamCoordinates {
	mat2 basis;
	mat2 uv_from_axes;
	vec2 uv;
	mat2 uv_gradient;
};

FoamCoordinates foam_coordinates(vec2 parcel, mat2 parcel_grad, vec2 heading, out float eddy, out float froth) {
	FoamCoordinates c;
	c.basis = transpose(wind_frame(normalize(heading)));
	vec2 axes = c.basis * parcel;
	mat2 gradient = c.basis * parcel_grad;
	vec2 eddy_scale = vec2(0.075, 0.042);
	vec2 froth_scale = vec2(0.16, 0.27);
	eddy = textureGrad(breakup, axes * eddy_scale, gradient[0] * eddy_scale, gradient[1] * eddy_scale).r;
	vec2 roll = axes * froth_scale + vec2(0.64, -0.39) * eddy;
	froth = textureGrad(breakup, roll, gradient[0] * froth_scale, gradient[1] * froth_scale).r;
	FoamPatch patch = foam_patch_at(axes - wave_clock * PRIMARY_WEB_DRIFT_MPS);
	c.uv = patch.point * FOAM_WEB_UV_PER_M;
	c.uv_from_axes = mat2(patch.tangent[0] * FOAM_WEB_UV_PER_M, patch.tangent[1] * FOAM_WEB_UV_PER_M);
	c.uv_gradient = c.uv_from_axes * gradient;
	return c;
}

struct FoamDetail {
	bool retained;
	bool submerged;
	bool relief;
};

vec2 foam_grain_uv(FoamCoordinates c, mat2 grain_basis) {
	return grain_basis * (c.uv - wave_clock * (FINE_WEB_DRIFT_MPS - PRIMARY_WEB_DRIFT_MPS) * FOAM_WEB_UV_PER_M);
}

float grain_density(vec2 grain) {
	return clamp(0.48 + 2.7 * (grain.x - 0.5) + 0.42 * (grain.y - 0.5), 0.0, 1.0);
}

float submerged_wall(vec2 uv, mat2 gradient) {
	// Several fine bubbles contribute along a refracted path through the aerated layer.
	vec2 texels = vec2(textureSize(wind_sea_detail, 0));
	float spread = max(length(gradient[0] * texels), length(gradient[1] * texels));
	float lod = log2(max(SUBMERGED_MIN_FOOTPRINT_TEXELS, spread));
	return textureLod(wind_sea_detail, uv, lod).b;
}

RetainedFoam retained_pattern(FoamCoordinates c, vec2 parcel, mat2 parcel_grad, mat2 drift_grad,
		mat2 grain_basis, vec4 grain_and_noise, vec2 parallax_m, bool submerged) {
	bool turning = any(notEqual(ocean_wind, foam_drift_heading));
	if (turning) {
		c = foam_coordinates(parcel, parcel_grad, foam_drift_heading, grain_and_noise.z, grain_and_noise.w);
	}
	mat2 grain_grad = grain_basis * c.uv_gradient;
	vec2 grain_uv = foam_grain_uv(c, grain_basis);
	vec2 grain = turning ? textureGrad(wind_sea_detail, grain_uv, grain_grad[0], grain_grad[1]).rb : grain_and_noise.xy;
	mat2 travel_scale = c.uv_from_axes * DRAINAGE_CYCLE_S;
	float coarse = drifting_film(c.uv, c.uv_gradient, travel_scale * foam_drift, travel_scale * drift_grad);
	float fine = grain.y * (0.48 + 0.35 * grain_and_noise.z);
	float turbulence = dot(grain_and_noise.zw, vec2(0.60, 0.40));
	RetainedFoam film = RetainedFoam(max(coarse, fine), grain.y, grain_density(grain), turbulence, 0.0);
	if (submerged) {
		vec2 offset = grain_basis * c.uv_from_axes * c.basis * parallax_m;
		film.submerged = submerged_wall(grain_uv + offset, grain_grad);
	}
	return film;
}

FoamPattern foam_pattern(vec2 parcel, mat2 parcel_grad, mat2 drift_grad, vec2 parallax_m, FoamDetail detail) {
	FoamPattern pat;
	FoamCoordinates c = foam_coordinates(parcel, parcel_grad, ocean_wind, pat.eddy, pat.froth);
	pat.web = textureGrad(wind_sea_detail, c.uv, c.uv_gradient[0], c.uv_gradient[1]).b;
	mat2 grain_basis = wind_frame(vec2(0.80, 0.60)) * FOAM_GRAIN_SCALE;
	mat2 grain_grad = grain_basis * c.uv_gradient;
	vec2 grain_uv = foam_grain_uv(c, grain_basis);
	vec4 grain = textureGrad(wind_sea_detail, grain_uv, grain_grad[0], grain_grad[1]);
	pat.grains = grain_density(grain.rb);
	pat.film = detail.retained
			? retained_pattern(c, parcel, parcel_grad, drift_grad, grain_basis, vec4(grain.rb, pat.eddy, pat.froth), parallax_m, detail.submerged)
			: RetainedFoam(grain.b * (0.48 + 0.35 * pat.eddy), grain.b, pat.grains, 0.0, 0.0);
	pat.sun_occlusion = 0.0;
	if (detail.relief) {
		vec2 offset = grain_basis * c.uv_from_axes * c.basis * coastal_horizontal_direction(sea_scatter_to_sun) * FOAM_SHADOW_STEP_M;
		float lit_wall = textureGrad(wind_sea_detail, grain_uv + offset, grain_grad[0], grain_grad[1]).b;
		pat.sun_occlusion = max(0.0, lit_wall - grain.b);
	}
	return pat;
}

float eroded_foam(float wall, float filter_width, float density) {
	// A margin accounts for the antialiasing shoulder even at zero concentration.
	float threshold = mix(1.18, 0.10, sqrt(clamp(density, 0.0, 1.0)));
	return smoothstep(threshold - filter_width, threshold + filter_width, wall);
}

float fresh_foam_weight(float breaker) {
	return smoothstep(FRESH_FOAM_BREAKING_RANGE.x, FRESH_FOAM_BREAKING_RANGE.y, breaker);
}

float offshore_whitecap_gain(vec2 parcel, mat2 gradient, float breaker, float depth_m, float view_range) {
	const vec2 DEPTH_M = vec2(12.0, 22.0);
	const vec2 VIEW_RANGE_M = vec2(24.0, 46.0);
	// Elongate breakup slightly across the wind so breaking crests form ragged curved ribbons instead of round dots.
	const vec2 PATCH_UV_PER_M = vec2(0.038, 0.017);
	const float GROUP_SCALE = 0.36;
	float offshore = smoothstep(DEPTH_M.x, DEPTH_M.y, depth_m) * smoothstep(VIEW_RANGE_M.x, VIEW_RANGE_M.y, view_range);
	if (breaker <= 0.0 || offshore <= 0.0) return 1.0;

	// Filter the patch envelope independently of the microscopic foam walls so grazing rays retain lateral gaps.
	mat2 axes = transpose(wind_frame(normalize(ocean_wind)));
	vec2 uv = (axes * parcel) * PATCH_UV_PER_M;
	vec2 dx = (axes * gradient[0]) * PATCH_UV_PER_M;
	vec2 dy = (axes * gradient[1]) * PATCH_UV_PER_M;
	float group = textureGrad(whitecap_breakup, uv * GROUP_SCALE + vec2(0.31, 0.73), dx * GROUP_SCALE, dy * GROUP_SCALE).r;
	vec2 warped_uv = uv + vec2(0.28, -0.22) * (group - 0.5);
	float patch = textureGrad(whitecap_breakup, warped_uv, dx, dy).r;
	float sea_energy = smoothstep(1.30, 2.50, wave_scale);
	float floor_gain = mix(0.04, 0.20, sea_energy);
	float gain = mix(floor_gain, 1.62, smoothstep(mix(0.38, 0.25, sea_energy), mix(0.62, 0.70, sea_energy), patch));
	float strong = smoothstep(mix(0.68, 0.54, sea_energy), 0.94, breaker);
	if (strong > 0.0 && gain < 1.12) {
		gain = mix(gain, 1.12, strong * smoothstep(0.44, 0.68, group));
	}
	return mix(1.0, gain, offshore);
}

vec2 mean_whitecap_coverage(float breaker) {
	float fresh = fresh_foam_weight(breaker);
	vec3 powers = vec3(1.0, fresh, fresh * fresh);
	vec2 mean = fresh * vec2(dot(WHITECAP_MEAN_COEFFICIENTS, powers), dot(CORE_MEAN_COEFFICIENTS, powers));
	return clamp(mean, vec2(0.0), vec2(1.0));
}

vec2 filtered_whitecap_coverage(float breaker, float footprint) {
	float offset = footprint * BREAKER_FOOTPRINT_OFFSET;
	return 0.5 * (mean_whitecap_coverage(breaker - offset) + mean_whitecap_coverage(breaker + offset));
}

float whitecap_filter_weight(mat2 parcel_grad, float view_range) {
	float pixel_m = max(length(parcel_grad[0]), length(parcel_grad[1]));
	return max(smoothstep(WHITECAP_FILTER_RANGE_M.x, WHITECAP_FILTER_RANGE_M.y, view_range),
			smoothstep(WHITECAP_FILTER_FOOTPRINT_M.x, WHITECAP_FILTER_FOOTPRINT_M.y, pixel_m));
}

vec2 fresh_coverage(FoamPattern pat, float fresh) {
	float turbulence = 0.60 * pat.eddy + 0.40 * pat.froth;
	float pile = turbulence + 0.31 * fresh + 0.10 * (pat.grains - 0.5);
	// Reserve solid opaque cores for true boiling lips so lacy foam webbing keeps dark water holes visible.
	float core = fresh * smoothstep(0.72, 0.94, pile);
	float strands = fresh * pat.web * (0.38 + 0.36 * pat.grains) * smoothstep(0.38, 0.74, turbulence);
	return vec2(mix(strands, 1.0, core), core);
}

void add_breaker_core(inout Whitewater water, float coverage) {
	float core = clamp(coverage, 0.0, 1.0);
	water.surface_foam = mix(water.surface_foam, 1.0, core);
	water.aerated_core = mix(water.aerated_core, 1.0, core);
}

void add_breaker_core(inout Whitewater water, float coverage, float sun_occlusion) {
	float covered = clamp(coverage, 0.0, 1.0);
	float visible_prior_core = water.aerated_core * (1.0 - covered);
	float blocked = water.sun_occlusion * visible_prior_core + covered * sun_occlusion;
	add_breaker_core(water, covered);
	water.sun_occlusion = blocked / max(water.aerated_core, 0.00001);
}

Whitewater finish_foam(float air, vec2 crest, float film, float submerged, float occlusion) {
	vec2 coverage = vec2(mix(film, 1.0, crest.x), crest.y);
	vec2 visible = clamp(coverage * whitecap_strength, vec2(0.0), vec2(1.0)) * (1.0 - anomaly);
	float bubbles = clamp(air * whitecap_strength, 0.0, 1.0) * (1.0 - anomaly);
	return Whitewater(bubbles, visible.x, visible.y, min(1.0, submerged * whitecap_strength) * (1.0 - anomaly), occlusion);
}

float offshore_film(float turbulence, vec2 wall_and_width, float density) {
	float raft = smoothstep(0.38, 0.68, turbulence);
	float wall = wall_and_width.x * mix(0.65, 1.0, raft);
	float threshold = mix(THIN_FILM_THRESHOLD.x, THIN_FILM_THRESHOLD.y, min(density, 1.0));
	return THIN_FILM_COVERAGE * smoothstep(threshold - wall_and_width.y, threshold + wall_and_width.y, wall);
}

float backwash_threads(RetainedFoam film, float density, float column, float filter_width, float pixel_m) {
	float dilution = smoothstep(BACKWASH_DILUTION_DEPTH_M.x, BACKWASH_DILUTION_DEPTH_M.y, column);
	float threads = draining_shore_film(vec2(film.wall, film.fine_wall), film.turbulence, density, dilution, filter_width, pixel_m);
	return threads * mix(0.62, 0.38, dilution) * mix(0.80, 1.0, film.grains);
}

Whitewater resolved_foam(FoamPattern pat, vec3 history, vec2 crest, float air, vec3 wall_footprint, float resolved, float column) {
	float old_film = offshore_film(pat.film.turbulence, wall_footprint.xy, dot(history.rg, vec2(0.38, 1.10)));
	float shore = backwash_threads(pat.film, history.b, column, wall_footprint.y, wall_footprint.z);
	float submerged = eroded_foam(pat.film.submerged, 0.16, history.g) * (0.10 * resolved);
	return finish_foam(air, crest, max(old_film, shore), submerged, pat.sun_occlusion * resolved);
}

void add_contact_foam(inout Whitewater water, WaterContact contact, vec2 p, FoamPattern pat, float shore) {
	if (shore <= SHORE_CONTACT_FOAM_RANGE.x) return;
	vec2 wash = contact_foam_weights(contact, p, orbital_sweep, wave_clock, squall, pat.eddy, pat.froth, pat.grains);
	wash *= smoothstep(SHORE_CONTACT_FOAM_RANGE.x, SHORE_CONTACT_FOAM_RANGE.y, shore) * (1.0 - anomaly);
	add_breaker_core(water, wash.x);
	water.entrained_air = min(1.0, water.entrained_air + wash.y);
}

vec2 spilling_foam(FoamPattern pat, float spill) {
	// Sand contours live in displaced coast coordinates; swell compression uses the pre-displacement parcel.
	vec2 uv = (water_position.xz - crest_front_domain.xy) * crest_front_domain.z + 0.5;
	float active = crest_front_domain.w * (1.0 - smoothstep(0.36, 0.49, max(abs(uv.x - 0.5), abs(uv.y - 0.5))));
	if (spill <= 0.0 || active <= 0.0) return vec2(0.0);
	float ridge = textureLod(crest_front_field, uv, 0.0).g * active;
	float core = smoothstep(0.025, 0.43, ridge) * smoothstep(0.035, 0.56, spill);
	float clumps = smoothstep(0.28, 0.70, 0.26 * pat.froth + 0.39 * pat.web + 0.35 * pat.grains);
	float air = core * mix(0.21, 1.0, clumps);
	return vec2(air, air * mix(0.69, 1.0, clumps));
}

vec2 beach_foam_coverage(FoamPattern pat, float breaker, float spill, float resolved) {
	float plunge = plunging_water_fraction();
	float roller = smoothstep(0.35, 0.92, min(breaker, spill));
	float aeration = smoothstep(0.28, 0.68, 0.67 * pat.eddy + 0.33 * pat.froth);
	vec2 cap = roller * aeration * vec2(0.32 + 0.60 * pat.froth, 0.19 + 0.51 * pat.froth);
	if (resolved > 0.0 && spill > 0.0) cap = max(cap, spilling_foam(pat, spill) * mix(1.0, PLUNGING_SHOULDER_AERATION, plunge));
	return cap * resolved;
}

struct SeaFoamFootprint {
	mat2 gradient;
	float optical_weight;
};

Whitewater breaking_water(vec2 p, vec2 depths, WaterContact contact, float view_range, vec2 parallax_m, float spill,
		SeaFoamFootprint footprint, vec2 swell_gradient) {
	vec2 parcel = p - orbital_sweep;
	float height_m = shaded_crest_height * max(0.001, wave_scale);
	float instability = hill_breaking_weight(parcel, hill_face, height_m, crest_compression, swell_gradient, depths.x);
	float breaker = max(crest_front_breaking(parcel, instability), spill);
	vec3 history = foam_history_at(p);
	mat2 parcel_grad = footprint.gradient;
	mat2 drift_grad = mat2(dFdx(foam_drift), dFdy(foam_drift));
	float filter_weight = whitecap_filter_weight(parcel_grad, view_range);
	// On shallow water the footprint uses mesh slopes before the screen-space curvature correction.
	float footprint_source = hill_surface_active
			? hill_breaking_weight(parcel, hill_face, height_m,
				mix(mesh_crests.z, crest_compression, footprint.optical_weight),
				mix(mesh_slopes.xy, swell_gradient, footprint.optical_weight), depths.x) : instability;
	float footprint_breaker = hill_surface_active ? max(crest_front_breaking(parcel, footprint_source), spill) : breaker;
	float offshore_depth = smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, depths.x / shoreline_extent);
	// Linearly rescale offshore onset instead of double-smoothstepping so storm crests break crisply while breeze stays clean.
	float offshore_onset = mix(0.24, 0.14, squall);
	float offshore_breaker = clamp((breaker - offshore_onset) / (1.0 - offshore_onset), 0.0, 1.0);
	float visible_breaker = spill > 0.0 ? breaker : mix(breaker, offshore_breaker, offshore_depth);
	float breaker_width = fwidth(footprint_breaker);
	vec2 distant = filter_weight > 0.0 ? filtered_whitecap_coverage(visible_breaker, breaker_width) : vec2(0.0);
	float fresh = fresh_foam_weight(visible_breaker);
	float cap_gain = spill > 0.0 ? 1.0 : offshore_whitecap_gain(parcel, parcel_grad, fresh, depths.x / shoreline_extent, view_range);
	distant = min(vec2(1.0), distant * cap_gain);
	float air = dot(vec3(visible_breaker, history.rg), vec3(0.15, 0.38, 0.48));
	bool retained = max(max(history.r, history.g), history.b) > MIN_VISIBLE_FOAM_FILM;
	bool needs_pattern = retained || (fresh > 0.0 && filter_weight < 1.0);
	FoamPattern pat = FoamPattern(0.0, 0.0, 0.0, 0.0, RetainedFoam(0.0, 0.0, 0.0, 0.0, 0.0), 0.0);
	bool coastal = history.b > SHORE_CONTACT_FOAM_RANGE.x;
	if (needs_pattern) pat = foam_pattern(parcel, parcel_grad, drift_grad, parallax_m,
			FoamDetail(retained, history.g > MIN_VISIBLE_FOAM_FILM && filter_weight < 1.0, (fresh > 0.0 || coastal) && filter_weight < 1.0));
	float wall = pat.film.wall;
	// Evaluate derivatives on the converged quad, before testing the per-pixel history.
	float width = clamp(0.5 * fwidth(wall), 0.035, 0.16);
	if (!needs_pattern) return finish_foam(air, distant * filter_weight, 0.0, 0.0, 0.0);
	vec2 crest = mix(min(vec2(1.0), fresh_coverage(pat, fresh) * cap_gain), distant, filter_weight);
	crest = max(crest, beach_foam_coverage(pat, breaker, spill, 1.0 - filter_weight));
	Whitewater water = resolved_foam(pat, history, crest, air, vec3(wall, width, max(length(parcel_grad[0]), length(parcel_grad[1]))), 1.0 - filter_weight, depths.y);
	add_contact_foam(water, contact, p, pat, history.b);
	return water;
}

vec3 sea_slope_vector(vec2 slope) {
	return vec3(-slope.x, 1.0, -slope.y);
}

vec3 wind_ruffled_normal(vec2 surface_gradient, vec2 offshore_slope, vec2 fine_slope, float foam) {
	mat2 parcel_to_world = mat2(inverse_surface_map.xy, inverse_surface_map.zw);
	vec2 mapped = parcel_to_world * fine_slope;
	// Unresolved folding of a spilling crest cannot amplify metre-scale ripples without limit.
	mapped *= min(1.0, MAX_DETAIL_SLOPE_GAIN * length(fine_slope) / max(length(mapped), 0.0001));
	return normalize(sea_slope_vector(surface_gradient + offshore_slope + mapped * (1.0 - 0.72 * foam)));
}

vec3 anomaly_pigment(vec2 p) {
	float interference = 0.5 + 0.5 * sin(length(p * 0.065) + texture(breakup, p * 0.018).r * 4.0);
	return mix(vec3(0.006, 0.014, 0.022), vec3(0.032, 0.016, 0.055), interference);
}

vec3 sea_foam_albedo(Whitewater water, float reflection_cover, float fresnel) {
	float foam = water.surface_foam;
	float wet = (foam - reflection_cover) / max(foam, MIN_VISIBLE_FOAM_FILM);
	vec3 pigment = FOAM_STRAND_ALBEDO * (foam - water.aerated_core) + AERATED_CORE_ALBEDO * water.aerated_core;
	return pigment * (1.0 - fresnel * wet);
}

float windrow_foam(vec2 parcel, vec2 swell_gradient) {
	float forcing = windrow_forcing(sea_wind_speed_mps);
	if (forcing <= 0.0 || anomaly >= 1.0 || whitecap_strength == 0.0) return 0.0;
	float rows = windrow_cover(parcel, ripple_headings.zw, wave_clock) * ripple_exposure.y;
	if (ripple_blend < 1.0) {
		float old = windrow_cover(parcel, ripple_headings.xy, wave_clock) * ripple_exposure.x;
		rows = mix(old, rows, ripple_blend);
	}
	float slope = smoothstep(0.02, 0.28, length(swell_gradient));
	return MAX_WINDROW_COVER * rows * slope * forcing * (1.0 - anomaly) * whitecap_strength;
}

float foam_reflection_cover(float foam, float view_range) {
	float close = 1.0 - smoothstep(WET_FOAM_RANGE_M.x, WET_FOAM_RANGE_M.y, view_range);
	float thin = 1.0 - smoothstep(WET_FOAM_COVERAGE_RANGE.x, WET_FOAM_COVERAGE_RANGE.y, foam);
	return foam * (1.0 - WET_FOAM_REFLECTANCE_FRACTION * close * thin);
}

float offshore_optical_weight(float column_m) {
	if (!voyage_open_water || anomaly >= 1.0 || hill_macro_only() || hill_view_mode >= 3 ||
			cross_sea_primary.w > 0.0 || cross_sea_secondary.w > 0.0 || hill_fft_frequency() != 1.0)
		return 0.0;
	return smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, column_m);
}

vec2 offshore_wave_gains(vec2 parcel) {
	if (!hill_surface_active) return vec2(1.0);
	HillWaveFrame frame = hill_wave_frame(hill_face, hill_wave_control_mask(parcel));
	return vec2(frame.amplitude * frame.vertical.y, frame.horizontal);
}

vec4 offshore_crest_form(vec2 parcel, float pixel_m, vec2 wave_gains, mat3 wind_gains, out vec2 slope,
		inout FftOpticalSlopes cache) {
	const float CREST_FILTER_PIXELS = 4.0;
	vec3 displacement;
	mat2 mapping;
	vec4 curvature;
	BandedWaveOrbit bands = sample_nominal_crest_orbits(parcel, CREST_FILTER_PIXELS * pixel_m, orbital_steepness,
			wind_gains, curvature, cache);
	sum_wave_orbit_bands(bands, displacement, slope, mapping);
	slope *= wave_gains.x;
	float squeeze = 1.0 - determinant(mat2(1.0) + wave_gains.y * (mapping - mat2(1.0)));
	return vec4(wave_gains.x * vec3(displacement.y, max(displacement.y, bands.detail.displacement.y),
			dot(curvature, CREST_CURVATURE_BAND_WEIGHT)), squeeze);
}

float ordinary_crest_foam(float column_m, float pixel_m, vec2 crest) {
	const vec2 CREST_WIND_MPS = vec2(6.5, 15.0);
	const vec2 GALE_CREST_WIND_MPS = vec2(10.5, 19.0);
	const vec2 GALE_RESOLVED_PEAK_M = vec2(0.35, 1.65);
	if (column_m <= OFFSHORE_WHITECAP_DEPTH_M.x || sea_wind_speed_mps <= CREST_WIND_MPS.x || pixel_m >= GALE_RESOLVED_PEAK_M.y) return 0.0;
	float depth = smoothstep(OFFSHORE_WHITECAP_DEPTH_M.x, OFFSHORE_WHITECAP_DEPTH_M.y, column_m);
	float wind = smoothstep(CREST_WIND_MPS.x, CREST_WIND_MPS.y, sea_wind_speed_mps);
	float gale = smoothstep(GALE_CREST_WIND_MPS.x, GALE_CREST_WIND_MPS.y, sea_wind_speed_mps);
	vec2 resolved_peak_m = mix(vec2(0.22, 0.72), GALE_RESOLVED_PEAK_M, gale);
	float resolved = 1.0 - smoothstep(resolved_peak_m.x, resolved_peak_m.y, pixel_m);
	if (depth * wind * resolved == 0.0) return 0.0;
	vec2 curvature_per_m = mix(vec2(0.21, 0.46), vec2(0.14, 0.38), gale);
	vec2 elevation_m = mix(vec2(0.17, 0.42), vec2(0.12, 0.36), gale);
	float sharp = smoothstep(curvature_per_m.x, curvature_per_m.y, crest.y);
	float peak = smoothstep(elevation_m.x, elevation_m.y, crest.x);
	return mix(0.20, 0.46, gale) * depth * sharp * peak * wind * resolved;
}

float sea_pixel_slope_variance(vec2 slope) {
	vec2 gx = dFdx(slope), gy = dFdy(slope);
	return (dot(gx, gx) + dot(gy, gy)) / 12.0;
}

vec3 sea_face_normal(vec2 surface_gradient, float foam, float reflection_cover, float macro_variance, vec2 offshore_slope, float column_m, float capillary_gain,
		WhirlpoolOptics wp, out float roughness, out float glint_variance, out vec2 wind_slope) {
	vec2 parcel = water_position.xz - orbital_sweep + wp.fft_warp_m * 0.55;
	wind_slope = vec2(0.0);
	if (anomaly >= 1.0) {
		roughness = CALM_WATER_ROUGHNESS;
		glint_variance = 0.0;
		return normalize(sea_slope_vector(surface_gradient));
	}
	float amplitude = wind_ripple_amplitude(sea_wind_speed_mps, ripple_gain, anomaly) * capillary_gain;
	WindFace face = sample_near_wind_face(parcel, wave_clock, squall, amplitude,
			ripple_headings, ripple_blend, ripple_exposure, residual_wind_train_gain(column_m));
	if (wp.swirl_weight > 0.0) {
		face.slope = mix(face.slope, wp.water_ripple_slope, wp.swirl_weight);
		face.variance = mix(face.variance, wp.water_ripple_variance, wp.swirl_weight);
		face.base_roughness = mix(face.base_roughness, MIN_WATER_ROUGHNESS + 0.04 + 0.03 * squall, wp.swirl_weight);
	}
	wind_slope = face.slope;
	// The FFT normals are vertex-filtered. Integrate their remaining variation over the pixel into the GGX lobe.
	roughness = mix(wind_face_roughness(face, macro_variance, glint_variance), THICK_FOAM_ROUGHNESS, reflection_cover);
	return wind_ruffled_normal(surface_gradient, offshore_slope, face.slope, foam);
}

vec3 water_sky_fill() {
	return sea_sky_fill * (sea_wall_skylight / cloud_wall_light_carriers.z);
}

vec3 water_column_skylight() {
	const vec3 CLEAR_DAY = vec3(0.80, 0.94, 1.14);
	// Desaturated overcast skylight prevents diffuse pelagic water from glowing bright blue under heavy cloud decks.
	const vec3 OVERCAST_DAY = vec3(0.62, 0.68, 0.76);
	const vec3 TWILIGHT = vec3(1.12, 0.94, 0.92);
	const vec3 NIGHT = vec3(0.56, 0.78, 1.00);
	const float FULL_CLOUD_COLOR_SUN_ELEVATION = 0.20;
	// The solar shadow maps switch off at sunset. Fade their color influence before that boundary.
	float cloud_weight = smoothstep(0.0, FULL_CLOUD_COLOR_SUN_ELEVATION, solar_direction.y);
	float shade = (1.0 - sea_incident_solar_transmission(sea_sun_visibility)) * cloud_weight;
	float open_sky = (1.0 - shade) * (1.0 - squall);
	vec3 day = mix(OVERCAST_DAY, CLEAR_DAY, open_sky);
	vec3 filter = mix(NIGHT, day, sky_daylight());
	filter = mix(filter, TWILIGHT, twilight() * open_sky);
	const float WATER_COLUMN_SKY_RETURN = 0.36;
	float wall_sky = sea_wall_skylight / cloud_wall_light_carriers.z;
	vec3 base = water_sky_fill() * filter * WATER_COLUMN_SKY_RETURN;
	return (base + aurora_ambient * (0.30 * wall_sky)) * wave_sky_visibility;
}

float sun_through_wave() {
	return sea_sun_visibility * wave_sun_visibility;
}

vec3 sanitize_sea_normal(vec3 normal_ws, vec3 to_eye) {
	float nv = dot(normal_ws, to_eye);
	if (nv >= MIN_GRAZING_NORMAL_COSINE) return normal_ws;
	return normalize(normal_ws + to_eye * (MIN_GRAZING_NORMAL_COSINE - nv));
}

vec3 sea_deep_body_tint(float column_m, float crest_norm, vec2 macro_slope) {
	float pelagic = smoothstep(4.0, 18.0, column_m) * (1.0 - anomaly);
	if (pelagic <= 0.0) return vec3(1.0);
	float lift = smoothstep(-0.78, 0.65, crest_norm);
	vec3 depth_weight = mix(vec3(0.11, 0.17, 0.26), vec3(1.06, 1.09, 1.11), lift);
	float sun_face = clamp(-dot(macro_slope, coastal_horizontal_direction(sea_scatter_to_sun)), -0.45, 0.45);
	float incident_sun = sea_incident_solar_transmission(sun_through_wave());
	const float OVERCAST_SLOPE_RELIEF = 0.14;
	float relief = 1.0 + sun_face * mix(OVERCAST_SLOPE_RELIEF, 0.32, incident_sun * (1.0 - 0.55 * squall));
	return mix(vec3(1.0), depth_weight * relief, pelagic);
}

#include "res://world/weather/hills/ocean_hill_optics.gdshaderinc"

float reflected_wave_face(vec3 reflection_ray, float roughness, float foam) {
	float crest = sea_thin_crest(shaded_crest_height, crest_compression);
	float wave_horizon = mix(0.11 + 0.08 * squall, -0.02, crest);
	float spread = 0.15 + roughness * roughness;
	float occluded = 1.0 - smoothstep(wave_horizon - spread, wave_horizon + spread, reflection_ray.y);
	return 0.78 * occluded * (1.0 - foam) * (1.0 - anomaly);
}

vec3 sea_reflected_radiance(vec3 sky_ray, vec3 eye_m, vec3 nearby_water, float roughness, float foam) {
	// The ocean crosses the cliff GI volume. A single sky evaluation keeps its boundary out of the water.
	vec3 sample_ray = normalize(vec3(sky_ray.x, max(sky_ray.y, MIN_REFLECTION_SKY_Y), sky_ray.z));
	float visibility = sea_sky_geometry_visibility(water_position, sample_ray, roughness);
	vec3 sky = vec3(0.0);
	if (visibility > 0.0) {
		float open_sector;
		vec3 atlas_ray = wall_reflection_ray(sample_ray, world_surface, eye_m, open_sector);
		float horizon = wall_horizon_transmission(world_surface, sample_ray, sea_wall_skylight);
		sky = visibility * local_reflected_sky(world_surface * 0.001, sample_ray, atlas_ray, roughness,
				vec2(squall, anomaly), horizon, open_sector);
	}
	vec3 reflected = voyage_structure_reflected_radiance(sky, world_surface, sample_ray, roughness);
	return mix(reflected, nearby_water, reflected_wave_face(sky_ray, roughness, foam));
}

void blend_sea_horizon(vec3 ray, float range_m, inout vec3 albedo, inout vec3 emission) {
	const vec2 SPRAY_WIND_MPS = vec2(8.5, 22.0);
	const vec2 HAZE_START_M = vec2(300.0, 175.0);
	const vec2 MAX_HORIZON_BLEND = vec2(0.22, 0.44);
	// Keep foreground troughs ink-dark while wind-blown sea mist softens distant wave trains and tall breaking crests.
	float spray_wind = smoothstep(SPRAY_WIND_MPS.x, SPRAY_WIND_MPS.y, sea_wind_speed_mps) * (1.0 - anomaly);
	float start_m = mix(HAZE_START_M.x, HAZE_START_M.y, spray_wind);
	if (range_m <= start_m && spray_wind <= 0.0) return;
	float optical_depth = max(0.0, range_m - start_m) / mix(580.0, 320.0, max(squall, spray_wind));
	float absorbed = 1.0 - exp(-optical_depth * optical_depth);
	float haze = mix(MAX_HORIZON_BLEND.x, MAX_HORIZON_BLEND.y, spray_wind)
			* mix(smoothstep(start_m, 1100.0, range_m), absorbed, sea_reference_optics * (1.0 - anomaly));
	float crest_mist = 0.24 * spray_wind * smoothstep(0.28, 0.92, shaded_crest_height) * smoothstep(65.0, 240.0, range_m);
	haze = clamp(haze + crest_mist * (1.0 - haze), 0.0, 0.68);
	if (haze <= 0.0) return;
	albedo *= 1.0 - haze;
	vec3 horizon = wall_twilight_radiance(horizon_light(ray, squall, anomaly), world_surface * 0.001, ray);
	emission = mix(emission, horizon * wall_horizon_transmission(world_surface, ray, sea_wall_skylight), haze);
}

vec3 offshore_glint(vec3 ray, vec3 normal_ws, float foam, float roughness) {
	if (beacon_lens.w < 1.0) return vec3(0.0);
	float light = beacon_irradiance(world_surface, beacon_lens, beacon_axis, true);
	if (light <= 0.0) return vec3(0.0);
	vec3 incident = normalize(beacon_lens.xyz - world_surface);
	vec3 half_sum = incident - ray;
	vec3 halfway = half_sum * inversesqrt(max(dot(half_sum, half_sum), 0.000001));
	float nl = max(0.0, dot(normal_ws, incident));
	float nv = max(0.0, dot(normal_ws, -ray));
	vec4 cosines = vec4(nl, nv, max(0.0, dot(normal_ws, halfway)), clamp(dot(incident, halfway), 0.0, 1.0));
	const float MAX_SEA_BEACON_GLINT = 3.0;
	vec3 gloss = min(vec3(MAX_SEA_BEACON_GLINT), ggx_reflection(cosines, max(roughness, 0.22),
		vec3(SEA_NORMAL_INCIDENCE_REFLECTANCE), 0.0));
	vec3 water_scatter = sea_column_light.rgb * sea_lamp_surface_transfer(cosines.xy);
	float crest = smoothstep(0.015, 0.21, nl) * (0.22 + 0.38 * (1.0 - nv));
	return light * beacon_radiance.rgb * (foam * (2.5 * nl + crest) + (gloss + water_scatter) * (1.0 - foam));
}

void shade_open_surface(vec3 ray, vec3 normal_ws, vec3 geometric_normal, vec2 swell_gradient, Whitewater whitewater,
		float reflection_cover, float roughness, float range_m, float contact_shadow, SeaBedSample bed,
		vec3 transmission_tint, out vec3 albedo, out vec3 emission) {
	float foam = whitewater.surface_foam;
	float fresnel = sea_rough_fresnel(dot(normal_ws, -ray), roughness, sea_reference_optics * (1.0 - anomaly));
	float transmitted = (1.0 - fresnel) * (1.0 - foam);
	float aeration = max(whitewater.entrained_air, 0.65 * projected_ridge_scatter());
	SeaMedium medium = sea_water_medium(squall, aeration);
	vec3 source = sea_volume_source(medium, -ray, water_column_skylight(), sun_through_wave());
	vec3 volume = sea_water_radiance(medium, source, bed.color, bed.view_and_column_m, sun_through_wave())
			* hill_water_tint() * sea_deep_body_tint(bed.view_and_column_m.y, shaded_crest_height, swell_gradient) * transmission_tint;
	float bubbles = transmitted * whitewater.submerged_foam;
	vec3 bubble_pigment = SUBMERGED_FOAM_ALBEDO * exp(-1.1 * RESIDUAL_BUBBLE_DEPTH_M * SEA_EXTINCTION_PER_M);
	// Submerged microbubble clouds scatter cool milky-slate skylight beneath surface lace without glowing cyan in troughs.
	float bubble_sky = mix(0.32, 1.0, wave_sky_visibility);
	vec3 bubble_glow = bubble_pigment * water_sky_fill() * (0.72 * bubble_sky * bubbles * (1.0 - anomaly)) * transmission_tint;
	albedo = sea_foam_albedo(whitewater, reflection_cover, fresnel) + bubble_pigment * (0.28 * bubbles) * transmission_tint;
	if (anomaly > 0.0) albedo += anomaly_pigment(water_position.xz) * (transmitted * anomaly);
	emission = volume * ((transmitted - bubbles * 0.45) * (1.0 - anomaly)) + bubble_glow;
	vec3 diffuse_sky = water_sky_fill() * (0.5 + 0.5 * normal_ws.y);
	if (sky_diffuse_strength > 0.0) {
		diffuse_sky = mix(diffuse_sky, sky_diffuse_irradiance(normal_ws) * sea_wall_skylight, sky_diffuse_strength);
	}
	emission += albedo * diffuse_sky;
	float reflected_weight = fresnel * (1.0 - reflection_cover);
	if (reflected_weight > 0.0) {
		vec3 reflected = sea_reflected_radiance(reflect(ray, normal_ws), world_surface - ray * range_m, source, roughness, reflection_cover);
		float trough_sky = mix(0.22, 1.0, wave_sky_visibility);
		emission += reflected * (reflected_weight * trough_sky);
	}
	emission += transmission_tint * hill_transmission_tint(ray) * sea_subsurface_radiance(geometric_normal, -ray, shaded_crest_height, crest_compression,
			vec2(whitewater.entrained_air, foam), anomaly, sun_through_wave(), squall, sea_wall_skylight / cloud_wall_light_carriers.z);
	blend_sea_horizon(ray, range_m, albedo, emission);
	emission += offshore_glint(ray, normal_ws, foam, roughness);
	const float CONTACT_SHADOW_STRENGTH = 0.32;
	float edge_shade = 1.0 - CONTACT_SHADOW_STRENGTH * contact_shadow * (1.0 - foam);
	albedo *= edge_shade;
	emission *= edge_shade;
}

bool hidden_by_view_medium(vec3 eye, vec2 uv, bool front) {
	// A steep folded crest can expose back faces in air. Keep the first interface consistent with the ray's near-plane medium.
	if (split_eye.w <= 0.0 || distance(split_eye.xyz, eye) >= 0.001) return false;
	vec4 corners = split_depths;
	float depth = mix(mix(corners.x, corners.y, uv.x), mix(corners.z, corners.w, uv.x), uv.y);
	return (depth > 0.0) == front;
}

Whitewater sample_water_face(vec2 uv, vec3 view_position, vec3 geometric_normal, vec2 swell_gradient, vec3 sounding, float view_range,
		mat4 inverse_projection, mat4 view, bool front, SeaFoamFootprint footprint, out float path_m, out SwashEdge edge) {
	if (!front) {
		path_m = 0.0;
		float opacity = underside_shore_opacity(water_position.xz, vec2(-sounding.z, sounding.y), water_position.y, view_range, length(fwidth(water_position.xz)));
		edge = SwashEdge(opacity, 0.0, 0.0, 0.0);
		return Whitewater(0.0, 0.0, 0.0, 0.0, 0.0);
	}
	WaterContact contact = sample_water_contact(uv, view_position, world_surface, geometric_normal, inverse_projection, view);
	path_m = contact.water_path_m;
	float bathymetric_column = water_position.y - sounding.z;
	float depth = shoreline_column(contact.wet_depth_m, contact.local_hit_weight, bathymetric_column, sounding.y);
	float advance = smoothstep(SWASH_FACE_SLOPE_RANGE.x, SWASH_FACE_SLOPE_RANGE.y, -dot(swell_gradient, shore_wave_heading));
	float runup = smoothstep(-0.12, 0.30, local_crest_m);
	if (depth < BEACH_BREAKER_LIMIT_M && sounding.y < SHELF_ROCK_FRACTION.y && anomaly < 1.0) {
		float spent = foam_history_at(water_position.xz).b;
		runup = max(runup, 0.72 * smoothstep(0.015, 0.28, spent));
	}
	SwashFlow flow = SwashFlow(orbital_sweep, advance, surveyed_sand(sounding.y) * (1.0 - anomaly), runup);
	edge = water_swash(water_position.xz, depth, bathymetric_column, contact.filter_m, view_range, flow);
	if (anomaly >= 1.0) return Whitewater(0.0, 0.0, 0.0, 0.0, 0.0);
	float mean_height = water_position.y - crest_height * max(0.001, wave_scale);
	vec3 incident = transpose(mat3(view)) * normalize(view_position);
	vec3 refracted = refract(incident, geometric_normal, AIR_TO_WATER_IOR);
	vec2 parallax = coastal_horizontal_direction(refracted) * (RESIDUAL_BUBBLE_DEPTH_M / max(0.4, -dot(refracted, geometric_normal)));
	float spill = spilling_shore_crest(local_crest_m, bathymetric_column, sounding.y);
	Whitewater whitewater = breaking_water(water_position.xz, vec2(sounding.x + mean_height, depth), contact, view_range, parallax, spill, footprint, swell_gradient);
	add_breaker_core(whitewater, edge.core * (1.0 - anomaly), edge.sun_occlusion);
	float windrow = windrow_foam(water_position.xz - orbital_sweep, swell_gradient);
	whitewater.surface_foam = max(whitewater.surface_foam, 0.60 * windrow);
	whitewater.submerged_foam = max(whitewater.submerged_foam, 0.95 * windrow);
	return whitewater;
}

vec3 shade_lower_face(vec3 world_normal, vec3 ray, vec2 sounding) {
	vec2 water_column = vec2(sounding.x + water_position.y, sounding.y);
	return submerged_interface_radiance(world_surface * 0.001, world_normal, ray, water_column, vec2(squall, anomaly),
			water_sky_fill(), sea_sun_visibility, sea_wall_skylight);
}

bool hidden_by_tide_pool(float connected) {
	bool cutout = u_TidePoolDebugMode == TIDE_DEBUG_CUTOUT && connected < MIN_OCEAN_COVER;
	return !cutout && (u_TidePoolDebugMode != TIDE_DEBUG_OFF || connected < MIN_OCEAN_COVER);
}

RockWash rock_face_wash(vec3 normal_ws, vec3 sightline, bool active) {
	vec3 surface_dx = dFdx(water_position);
	vec3 surface_dy = dFdy(water_position);
	if (!active || rock_lap_activity <= 0.0) return RockWash(0.0, 0.0, vec2(0.0), 1.0);
	vec3 section = rock_section(water_position.xz, water_position.y);
	vec3 surface_area = cross(surface_dx, surface_dy);
	float surface_up = abs(surface_area.y) / max(length(surface_area), 1e-12);
	float footprint_m = length(abs(surface_dx.xz) + abs(surface_dy.xz));
	vec3 refracted = refract(sightline, normal_ws, AIR_TO_WATER_IOR);
	vec2 offset = coastal_horizontal_direction(refracted) * (RESIDUAL_BUBBLE_DEPTH_M / max(0.4, -dot(refracted, normal_ws)));
	return rock_lapping(section, water_position.xz, offset, crest_height * wave_scale, footprint_m, surface_up);
}

void apply_pool_cover(float connected, inout vec3 pigment, inout vec3 emission, inout float specular, inout float opacity) {
	opacity *= connected;
	if (u_TidePoolDebugMode == TIDE_DEBUG_CUTOUT) {
		pigment = vec3(0.0);
		emission = vec3(1.0, 0.0, 1.0);
		specular = 0.0;
		opacity = 1.0;
	}
}

vec3 water_sounding(vec2 coast_xz, out float shelf_coverage) {
	float depth = voyage_shelf_depth(coast_xz, shelf_coverage);
	if (shelf_coverage > 0.0) return vec3(depth, 0.0, -depth);
	vec4 bed = coastal_bed_sample(coast_xz);
	float floor_m = tide_pool_in_survey(coast_xz) ? tide_pool_bed_height(coast_xz) : bed.a;
	return vec3(mix(BED_DEPTH_RANGE_M.x, BED_DEPTH_RANGE_M.y, bed.r), bed.g, floor_m);
}

float voyage_coast_surf_foam(float shelf_coverage, float column_m, vec4 obstacle_water, float view_range, float pixel_m) {
	const vec2 SIGHT_RANGE_M = vec2(150.0, 310.0);
	const vec2 FOAM_WET_EDGE_M = vec2(0.02, 0.14);
	const vec2 FOAM_DEPTH_M = vec2(0.45, 2.25);
	if (anomaly >= 1.0 || view_range >= SIGHT_RANGE_M.y) return 0.0;
	float activity = smoothstep(0.02, 0.18, wave_scale) * (1.0 - anomaly);
	if (activity <= 0.0) return 0.0;
	float structure_contact = voyage_structure_foam(water_position, view_range, pixel_m, orbital_sweep);
	float solid = voyage_solid_cover(obstacle_water);
	float reef = obstacle_water.b;
	float exposure = clamp(mix(0.24, 1.0, 1.0 - obstacle_water.r) + 0.45 * obstacle_water.a, 0.0, 1.28);
	float outer_depth = mix(FOAM_DEPTH_M.x, FOAM_DEPTH_M.y, 0.35 + 0.65 * squall) * mix(0.75, 1.25, exposure);
	bool shelf_surf = shelf_coverage > 0.0 && column_m > FOAM_WET_EDGE_M.x && column_m < max(0.46, outer_depth);
	float reef_column = reef > 0.0 ? water_position.y - voyage_reef_elevation(reef) : 0.0;
	float reef_depth = mix(0.65, 2.20, 0.35 + 0.65 * squall);
	bool reef_surf = reef > 0.0 && reef_column > -0.18 && reef_column < max(0.62, reef_depth);
	if (!shelf_surf && !reef_surf && solid <= 0.008 && structure_contact <= 0.0) return 0.0;

	float sight = 1.0 - smoothstep(SIGHT_RANGE_M.x, SIGHT_RANGE_M.y, view_range);
	float wave_y = crest_height * wave_scale;
	float crest_lift = smoothstep(-0.12, 0.44, wave_y);
	float wave_drive = mix(0.22 + 0.46 * squall, 1.0, crest_lift) * exposure;

	// Domain-warped North Sea foam web + fine grain matching ocean.gdshader's physical bubble scale.
	vec2 parcel = water_position.xz - orbital_sweep;
	vec2 eddy_uv = parcel * vec2(0.085, 0.055) - ocean_wind * (wave_clock * 0.011);
	float eddy = textureLod(breakup, eddy_uv, 0.0).r;
	vec2 froth_uv = parcel * vec2(0.18, 0.24) + vec2(0.55, -0.38) * eddy - ocean_wind * (wave_clock * 0.016);
	float froth = textureLod(breakup, froth_uv, 0.0).g;

	float density = 0.0;
	if (shelf_surf) {
		// Keep submerged flat sandbars translucent in troughs while passing crests break into lacy surf lines.
		float swash = smoothstep(FOAM_WET_EDGE_M.x, FOAM_WET_EDGE_M.y, column_m)
				* (1.0 - smoothstep(0.16, 0.46, column_m)) * mix(0.45, 0.92, wave_drive);
		float surf_zone = smoothstep(0.14, 0.36, column_m) * (1.0 - smoothstep(0.45, outer_depth, column_m));
		float roll = 0.5 + 0.5 * sin(column_m * 3.4 - wave_clock * 2.2 + 4.8 * eddy);
		float breaker_line = surf_zone * smoothstep(0.32, 0.86, roll) * smoothstep(-0.04, 0.38, wave_y + 0.14 * squall) * exposure;
		density = max(density, shelf_coverage * max(swash, breaker_line * 0.92));
	}
	if (reef_surf) {
		float rock_edge = smoothstep(-0.18, 0.10, reef_column) * (1.0 - smoothstep(0.18, 0.62, reef_column));
		float reef_shoal = smoothstep(0.04, 0.25, reef_column) * (1.0 - smoothstep(0.35, reef_depth, reef_column))
				* smoothstep(-0.04, 0.36, wave_y + 0.16 * squall);
		float reef_roll = 0.55 + 0.45 * sin(reef_column * 3.2 - wave_clock * 2.3 + 5.0 * froth);
		density = max(density, max(rock_edge * mix(0.55, 0.95, wave_drive), reef_shoal * reef_roll * exposure));
	}
	if (solid > 0.008) {
		float edge = smoothstep(0.012, 0.32, solid) * (1.0 - smoothstep(0.76, 0.995, solid));
		float rebound = smoothstep(0.008, 0.14, solid) * smoothstep(0.10, 0.50, obstacle_water.a)
				* (0.35 + 0.65 * smoothstep(-0.04, 0.38, wave_y));
		float lace = 0.58 + 0.42 * sin(dot(parcel, vec2(0.68, -0.54)) - wave_clock * 1.9 + 4.8 * froth);
		density = max(density, max(edge * lace * wave_drive, rebound * 0.78));
	}
	if (structure_contact > 0.0) {
		density = max(density, structure_contact * mix(0.72, 1.18, exposure) * mix(0.68, 1.0, wave_drive));
	}
	if (density <= 0.002) return 0.0;

	float far_filter = smoothstep(55.0, 155.0, view_range);
	float foam_wall = 0.55 + 0.45 * froth;
	if (far_filter < 1.0) {
		float texels = float(textureSize(wind_sea_detail, 0).x);
		vec2 web_uv = parcel * FOAM_WEB_UV_PER_M + vec2(0.28, -0.22) * eddy - wave_clock * vec2(0.018, -0.012);
		float web_mip = max(0.0, log2(max(1.0, pixel_m * 0.20 * texels)));
		float web = textureLod(wind_sea_detail, web_uv, web_mip).b;
		vec2 grain_uv = parcel * (FOAM_WEB_UV_PER_M * FOAM_GRAIN_SCALE) + vec2(-0.34, 0.41) * froth + wave_clock * vec2(0.032, 0.021);
		float grain_mip = max(0.0, log2(max(1.0, pixel_m * 0.74 * texels)));
		float fine = textureLod(wind_sea_detail, grain_uv, grain_mip).b;
		foam_wall = mix(max(web * 0.78, fine * (0.62 + 0.38 * froth)), foam_wall, far_filter);
	}
	float aa = mix(clamp(0.08 + 0.18 * pixel_m, 0.08, 0.24), 0.28, far_filter);
	float lacy = eroded_foam(foam_wall, aa, clamp(density * (0.68 + 0.48 * froth), 0.0, 1.0));
	float core = smoothstep(0.66, 0.96, density) * smoothstep(0.28, 0.70, froth);
	return clamp(mix(lacy * 0.88, 1.0, core) * sight * activity, 0.0, 0.96);
}

SeaBedSample resolve_sea_bed(SeaRefractionView eye, vec3 normal_view, float scene_path_m, vec3 sounding,
		float view_range, float cover, float foam, float reef) {
	float down = clamp(dot(eye.to_eye, eye.up), 0.0, 1.0);
	float descent = sqrt(1.0 - AIR_TO_WATER_IOR * AIR_TO_WATER_IOR * (1.0 - down * down));
	float column_m = max(0.0, water_position.y - sounding.z);
	vec3 bed_pigment = mix(SURVEYED_SAND_ALBEDO, SURVEYED_ROCK_ALBEDO, sounding.y);
	if (reef > 0.0) {
		float reef_column = max(0.0, water_position.y - voyage_reef_elevation(reef));
		if (reef_column < column_m) {
			bed_pigment = mix(bed_pigment, SURVEYED_ROCK_ALBEDO, 1.0 - smoothstep(4.0, 30.0, reef_column));
			column_m = reef_column;
		}
	}
	float sunlight = max(0.0, sea_scatter_to_sun.y) * sun_through_wave() * SURVEYED_BED_SUN_GAIN;
	vec3 bed_light = water_sky_fill() + sea_scatter_irradiance.rgb * sunlight;
	SeaBedSample surveyed = SeaBedSample(bed_pigment * bed_light, vec2(column_m / descent, column_m));
	if (view_range >= REFRACTION_VIEW_RANGE_M.y || anomaly == 1.0 || squall == 1.0 || foam == 1.0) return surveyed;
	vec2 scene_path = vec2(scene_path_m, scene_path_m * down);
	float weight = sea_refraction_weight(view_range, scene_path, cover, dot(normal_view, eye.to_eye));
	weight *= (1.0 - anomaly) * (1.0 - squall) * (1.0 - foam);
	return sample_sea_bed(eye, normal_view, scene_path, weight, surveyed);
}

#include "res://world/weather/wading/ripple_normal.gdshaderinc"

struct SeaShoreFace {
	Whitewater whitewater;
	SwashEdge edge;
	vec2 lap_slope;
	float path_m;
};

SeaShoreFace sample_shore_face(vec2 uv, vec3 view_position, vec3 sightline, vec3 geometric_normal, vec2 swell_gradient, vec3 sounding,
		float view_range, mat4 inverse_projection, mat4 view, bool front, SeaFoamFootprint footprint) {
	SeaShoreFace face;
	face.whitewater = sample_water_face(uv, view_position, geometric_normal, swell_gradient, sounding,
			view_range, inverse_projection, view, front, footprint, face.path_m, face.edge);
	RockWash lap = rock_face_wash(geometric_normal, sightline, front);
	face.edge.opacity = max(face.edge.opacity, lap.foam) * lap.feather;
	face.lap_slope = lap.slope;
	add_breaker_core(face.whitewater, lap.foam);
	face.whitewater.submerged_foam = max(face.whitewater.submerged_foam, lap.bubbles);
	face.whitewater.entrained_air = max(face.whitewater.entrained_air, 0.42 * lap.bubbles);
	return face;
}

void add_launch_contact(inout SeaShoreFace face, LaunchWaterline launch, float column_m, float view_range) {
	if (launch.edge_m >= LAUNCH_CONTACT_REACH_M) return;
	// A close hit on the vertical plating is not an exposed sandbank. Keep the water joined to the hull.
	float alongside = 1.0 - smoothstep(0.12, LAUNCH_CONTACT_REACH_M, launch.edge_m);
	float open_column = smoothstep(WATER_EDGE_DEPTH_M, 0.32, column_m);
	face.edge.opacity = mix(face.edge.opacity, 1.0, alongside * open_column);
	face.edge.contact_shadow *= 1.0 - alongside * open_column;
	float activity = launch.wet_side * open_column * (1.0 - anomaly) * (1.0 - smoothstep(22.0, 42.0, view_range));
	if (activity <= 0.0) return;
	const float LAUNCH_FOAM_WIDTH_SCALE = 0.54;
	vec3 coast_orbit = vec3(orbital_sweep.x, 0.0, orbital_sweep.y);
	vec2 orbit = (mat3(launch_hull_from_world) * transpose(mat3(coast_from_world)) * coast_orbit).xz;
	float footprint = clamp(length(fwidth(water_position.xz)), CONTACT_PIXEL_FILTER_M.x, CONTACT_PIXEL_FILTER_M.y);
	WaterContact contact;
	contact.edge_m = max(0.0, launch.edge_m) / LAUNCH_FOAM_WIDTH_SCALE;
	contact.filter_m = footprint / LAUNCH_FOAM_WIDTH_SCALE;
	contact.outward_xz = launch.outward;
	contact.visibility = activity;
	vec2 parcel = launch.local_xz - 0.55 * orbit;
	float eddy = swash_noise(parcel, wave_clock, footprint) + 0.5;
	vec2 grain_uv = parcel * vec2(1.32, 0.78) + vec2(0.028, -0.092) * wave_clock;
	float lod = log2(max(1.0, footprint * 1.32 * float(textureSize(wind_sea_detail, 0).x)));
	vec2 grains = textureLod(wind_sea_detail, grain_uv, lod).rb;
	vec2 wash = contact_foam_weights(contact, launch.local_xz, orbit, wave_clock, squall, eddy, grains.x, grains.y);
	add_breaker_core(face.whitewater, wash.x);
	face.whitewater.entrained_air = max(face.whitewater.entrained_air, wash.y);
}

void add_launch_wake(inout Whitewater water, vec2 wash, vec2 world_xz, float footprint) {
	if (max(wash.x, wash.y) <= WAKE_DENSITY_CUTOFF) return;
	// Texel-space noise stays on the chart when the physical world origin moves.
	vec2 parcel = (world_xz - launch_wake_bounds.xy) * launch_wake_bounds.z + launch_wake_torus_offset;
	const float WAKE_GRAIN_REPEAT = 67.0;
	float grain_rate = WAKE_GRAIN_REPEAT * launch_wake_bounds.z;
	float mip = max(0.0, log2(max(1.0, footprint * grain_rate * float(textureSize(wind_sea_detail, 0).x))));
	vec2 grain = textureLod(wind_sea_detail, parcel * WAKE_GRAIN_REPEAT, mip).rb;
	float lace = smoothstep(0.33, 0.68, grain.y + wash.x * 0.38);
	float core = wash.x * mix(0.28, 1.0, lace);
	add_breaker_core(water, core);
	water.submerged_foam = max(water.submerged_foam, wash.y * mix(0.20, 0.68, grain.x));
	water.entrained_air = max(water.entrained_air, 0.32 * wash.y);
}

vec3 sea_normal_with_shore_ripples(vec2 surface_gradient, float foam, float reflection_cover, float macro_variance, vec2 offshore_slope, float column_m, vec2 lap_slope, bool front,
		mat3 model, float capillary_gain, WhirlpoolOptics wp, out float roughness, out float glint_variance, out vec2 wind_slope) {
	vec3 ripple_normal = sea_face_normal(surface_gradient, foam, reflection_cover, macro_variance, offshore_slope, column_m, capillary_gain,
			wp, roughness, glint_variance, wind_slope);
	ripple_normal = wading_face(ripple_normal, water_position.xz, front);
	return model * normalize(ripple_normal - vec3(lap_slope.x, 0.0, lap_slope.y));
}

void shade_upper_face(SeaRefractionView eye, vec3 sightline, vec3 world_normal, vec3 geometric_normal, vec2 swell_gradient, mat3 view,
		vec3 sounding, vec2 range_and_path, SwashEdge edge, float connected, Whitewater whitewater,
		vec2 reflection_and_roughness, float reef, vec3 transmission_tint, out vec3 albedo, out vec3 emission) {
	float foam = whitewater.surface_foam;
	SeaBedSample bed = resolve_sea_bed(eye, normalize(view * geometric_normal), range_and_path.y, sounding,
			range_and_path.x, edge.opacity * connected, foam, reef);
	shade_open_surface(sightline, world_normal, geometric_normal, swell_gradient, whitewater, reflection_and_roughness.x,
			reflection_and_roughness.y, range_and_path.x, edge.contact_shadow, bed, transmission_tint, albedo, emission);
}

vec3 voyage_deep_sky(vec3 ray, vec3 eye_m, float roughness) {
	float open_sector;
	vec3 atlas_ray = wall_reflection_ray(ray, world_surface, eye_m, open_sector);
	if (sea_sky_bound && atlas_ray.y >= SEA_SKY_HORIZON_BLEND_HEIGHT && open_sector <= 0.0) {
		vec3 sky = sample_sea_sky_cache(sea_sky_coordinates(atlas_ray), roughness);
		return voyage_structure_reflected_radiance(sky, world_surface, ray, roughness);
	}
	float horizon_gain = wall_horizon_transmission(world_surface, ray, sea_wall_skylight);
	vec3 open_air = sea_reflection_air(world_surface * 0.001, ray, vec2(squall, anomaly));
	vec3 horizon = open_air * horizon_gain;
	if (!sea_sky_bound || atlas_ray.y <= 0.0) return voyage_structure_reflected_radiance(horizon, world_surface, ray, roughness);
	vec3 sky = sample_sea_sky_cache(sea_sky_coordinates(atlas_ray), roughness);
	float sky_path = mix(horizon_gain, 1.0, smoothstep(0.02, 0.12, ray.y));
	sky = mix(sky, open_air * sky_path, open_sector);
	vec3 radiance = mix(horizon, sky, smoothstep(0.0, SEA_SKY_HORIZON_BLEND_HEIGHT, atlas_ray.y));
	return voyage_structure_reflected_radiance(radiance, world_surface, ray, roughness);
}

float voyage_far_surface_weight(float view_range, float column, bool front) {
	const vec2 DETAIL_FADE_METERS = vec2(36.0, 88.0);
	const vec2 ANOMALY_FADE = vec2(0.0, 0.10);
	if (!voyage_open_water || !front) return 0.0;
	return smoothstep(DETAIL_FADE_METERS.x, DETAIL_FADE_METERS.y, view_range)
			* smoothstep(OFFSHORE_OPTICS_DEPTH_M.x, OFFSHORE_OPTICS_DEPTH_M.y, column)
			* (1.0 - smoothstep(ANOMALY_FADE.x, ANOMALY_FADE.y, anomaly));
}

float shade_voyage_depth(vec3 ray, vec3 macro_normal, vec2 swell_gradient, float view_range, float macro_variance, vec2 offshore_film, mat2 gradient, mat3 world_to_view, float capillary_gain,
		vec3 transmission_tint, float column_m, float rain_mask, WhirlpoolOptics wp, RogueWaveOptics rw, out vec3 normal, out vec3 pigment, out vec3 emission, out float roughness, out float glint_variance) {
	float resolved = voyage_wind_detail_weight(view_range);
	vec2 parcel = water_position.xz - orbital_sweep;
	vec4 grain = sample_voyage_wind_grain(parcel, ocean_wind, wave_clock, gradient);
	vec4 chop = sample_voyage_wind_chop(parcel, ocean_wind, wave_clock, gradient);
	float amplitude = wind_ripple_amplitude(sea_wind_speed_mps, ripple_gain, anomaly) * capillary_gain;
	WindFace face = voyage_wind_face(grain, resolved, squall, amplitude, ripple_blend, ripple_exposure);
	float chop_resolve = 1.0 - smoothstep(240.0, 850.0, view_range);
	float local_amp = amplitude * mix(ripple_exposure.x, ripple_exposure.y, ripple_blend);
	vec3 chop_slope = filtered_wind_slopes(chop, 0.34 + 0.34 * squall) * vec3(vec2(local_amp), local_amp * local_amp);
	face.slope += chop_slope.xy * chop_resolve;
	face.variance += chop_slope.z + dot(chop_slope.xy, chop_slope.xy) * (1.0 - chop_resolve * chop_resolve);
	if (wp.swirl_weight > 0.0) {
		face.slope = mix(face.slope, wp.water_ripple_slope * mix(0.45, 1.0, resolved), wp.swirl_weight);
		face.variance = mix(face.variance, wp.water_ripple_variance, wp.swirl_weight);
	}
	if (rw.activity > 0.0) {
		face.slope += rw.ripple_slope * mix(0.45, 1.0, resolved);
		face.variance += rw.ripple_variance;
	}
	vec2 ripple = face.slope;
	vec3 world_normal = sanitize_sea_normal(normalize(macro_normal + vec3(ripple.x, 0.0, ripple.y)), -ray);
	float whitecap = smoothstep(0.09, 0.21, crest_compression / hill_foam_threshold(parcel)) * smoothstep(0.16, 0.50, shaded_crest_height);
	whitecap = min(1.0, whitecap * hill_foam_gain(hill_face, normalize(ocean_wind)));
	float local_crest = resolved > 0.0 ? crest_front_breaking(parcel, whitecap) : whitecap;
	float breaker = mix(whitecap, local_crest, resolved);
	float far_onset = mix(0.20, 0.12, squall);
	breaker = clamp((breaker - far_onset) / (1.0 - far_onset), 0.0, 1.0);
	float lace_wall = 0.52 * grain.b + 0.48 * chop.b;
	// Carry broken whitecap ribbons onto distant storm swell crests beyond the 120 m history domain.
	float far_energy = smoothstep(1.30, 2.50, wave_scale) * smoothstep(110.0, 280.0, view_range) * (1.0 - smoothstep(750.0, 1450.0, view_range));
	float distant_ridge = far_energy * smoothstep(0.38, 0.95, shaded_crest_height) * smoothstep(0.18, 0.58, length(swell_gradient))
			* smoothstep(0.34, 0.72, lace_wall) * 0.52;
	float fresh = max(breaker * mix(0.48, smoothstep(0.30, 0.74, lace_wall), max(resolved, 0.60 * chop_resolve)), distant_ridge) * (1.0 - anomaly);
	fresh = min(1.0, fresh * offshore_whitecap_gain(parcel, gradient, max(breaker, distant_ridge), column_m / shoreline_extent, view_range));
	float ambient_keep = 1.0 - wp.ambient_foam_suppress * (1.0 - anomaly);
	fresh *= ambient_keep;
	float far_windrow = windrow_foam(parcel, swell_gradient);
	float suppressed_film = max(offshore_film.x, 0.60 * far_windrow) * ambient_keep;
	float wp_foam = max(wp.foam_strands, wp.foam_core) * (1.0 - anomaly);
	float wp_core = wp.foam_core * (1.0 - anomaly);
	float rw_foam = max(rw.foam_strands, rw.foam_core) * (1.0 - anomaly);
	float rw_core = rw.foam_core * (1.0 - anomaly);
	float foam = max(max(fresh, suppressed_film), max(wp_foam, rw_foam));
	roughness = mix(wind_face_roughness(face, macro_variance, glint_variance), THICK_FOAM_ROUGHNESS, foam);
	roughness = sea_rain_roughness(roughness, rain_mask, foam);
	float fresnel = sea_rough_fresnel(dot(world_normal, -ray), roughness, sea_reference_optics * (1.0 - anomaly));
	float core_share = clamp(max(max(wp_core, rw_core), 0.58 * fresh) / max(foam, 0.001), 0.0, 1.0);
	pigment = mix(FOAM_STRAND_ALBEDO, AERATED_CORE_ALBEDO, core_share) * foam;
	normal = normalize(world_to_view * world_normal);
	float bubble_cloud = clamp(max(max(offshore_film.y, 0.45 * breaker), 0.95 * far_windrow) * ambient_keep, 0.0, 1.0) * (1.0 - anomaly);
	float air = max(sea_reference_optics * max(max(0.24 * breaker, 0.65 * bubble_cloud), 0.65 * projected_ridge_scatter()) * ambient_keep,
			max(wp.entrained_air, rw.entrained_air) * (1.0 - anomaly));
	vec3 sky_col = water_column_skylight();
	vec3 volume = transmission_tint * hill_water_tint() * sea_deep_body_tint(column_m, shaded_crest_height, swell_gradient)
			* sea_volume_source(sea_water_medium(squall, air), -ray, sky_col, sun_through_wave());
	vec3 bubble_pigment = SUBMERGED_FOAM_ALBEDO * exp(-1.1 * RESIDUAL_BUBBLE_DEPTH_M * SEA_EXTINCTION_PER_M);
	volume += bubble_pigment * water_sky_fill() * (0.62 * mix(0.32, 1.0, wave_sky_visibility) * bubble_cloud * (1.0 - foam)) * transmission_tint;
	if (wp.activity > 0.0) {
		float pit_light = mix(1.0, 0.11, wp.bowl_occlusion * (1.0 - anomaly));
		volume *= pit_light;
		volume += whirlpool_turquoise_radiance(wp, sky_col, sun_through_wave(), squall, foam) * (1.0 - anomaly);
	}
	if (rw.crest_glow > 0.0) {
		volume += ring_wave_crest_radiance(rw, sky_col, sun_through_wave(), squall, foam) * (1.0 - anomaly);
	}
	vec3 far_reflect = reflect(ray, world_normal);
	vec3 far_sample_ray = normalize(vec3(far_reflect.x, max(far_reflect.y, MIN_REFLECTION_SKY_Y), far_reflect.z));
	vec3 reflection = voyage_deep_sky(far_sample_ray, world_surface - ray * view_range, roughness);
	reflection = mix(reflection, volume, reflected_wave_face(far_reflect, roughness, foam));
	reflection *= mix(0.22, 1.0, wave_sky_visibility);
	if (wp.bowl_occlusion > 0.0) {
		// Deep concave funnel walls occlude bright horizon sky reflections while keeping 3D tip geometry readable.
		reflection *= mix(1.0, 0.10, wp.bowl_occlusion * (1.0 - anomaly));
	}
	vec3 wp_foam_sky = water_sky_fill() * mix(1.0, 0.62, wp.bowl_occlusion * (1.0 - anomaly));
	if (wp_foam > 0.0 || rw_foam > 0.0) {
		float dusk_catch = (1.0 - smoothstep(0.18, 0.42, sea_scatter_to_sun.y)) * smoothstep(-0.04, 0.06, sea_scatter_to_sun.y);
		wp_foam_sky += (water_sky_fill() * 0.48 + sea_scatter_irradiance.rgb * 0.16) * (dusk_catch * max(wp_foam, rw_foam) * (1.0 - 0.5 * wp.bowl_occlusion));
	}
	float far_ripple_tone = wind_ripple_tone(ripple, ocean_wind, foam);
	if (wp.swirl_weight > 0.0) {
		far_ripple_tone = mix(far_ripple_tone, wind_ripple_tone(wp.water_ripple_slope, wp.swirl_dir, foam), wp.swirl_weight);
	}
	emission = pigment * wp_foam_sky + mix(volume, reflection, fresnel) * (1.0 - foam) * far_ripple_tone;
	if (sea_reference_optics > 0.0) emission += transmission_tint * hill_transmission_tint(ray) * sea_reference_optics * sea_subsurface_radiance(macro_normal, -ray, shaded_crest_height, crest_compression,
			vec2(air, foam), anomaly, sun_through_wave(), squall, sea_wall_skylight / cloud_wall_light_carriers.z) * mix(1.0, 0.15, wp.bowl_occlusion * (1.0 - anomaly));
	if (rain_mask > 0.001) {
		vec3 mist_color = sea_rain_foot_mist_color(water_sky_fill(), sea_scatter_irradiance.rgb,
				sea_incident_solar_transmission(sun_through_wave()), aurora_ambient, sea_wall_skylight / cloud_wall_light_carriers.z);
		apply_sea_rain_foot_mist(rain_mask, dot(world_normal, -ray), foam, mist_color, pigment, emission);
	}
	blend_sea_horizon(ray, view_range, pigment, emission);
	emission += offshore_glint(ray, world_normal, foam, roughness) * mix(1.0, 0.08, wp.bowl_occlusion * (1.0 - anomaly));
	return max(max(fresh, wp_core), rw_core);
}

struct VoyageDepthFace {
	vec3 normal;
	vec3 pigment;
	vec3 emission;
	float roughness;
	float glint_variance;
	float foam_core;
};

void blend_voyage_distance_lod(VoyageDepthFace far, float film, float far_weight,
		inout vec3 normal, inout vec3 pigment, inout vec3 emission, inout float roughness, inout float metallic,
		inout float alpha, inout vec2 foam_light, inout float surface_coverage) {
	normal = normalize(mix(normal, far.normal, far_weight));
	pigment = mix(pigment, far.pigment, far_weight);
	emission = mix(emission, far.emission, far_weight);
	roughness = mix(roughness, far.roughness, far_weight);
	metallic *= 1.0 - far_weight;
	alpha = mix(alpha, 1.0, far_weight);
	foam_light = mix(foam_light, vec2(far.foam_core, 0.0), far_weight);
	surface_coverage = mix(surface_coverage, max(far.foam_core, film), far_weight);
}

mat2 ocean_projected_footprint(vec3 view_position, mat3 view_to_coast, mat4 projection, vec2 viewport) {
	bool orthographic = projection[3][3] == 1.0;
	float depth = orthographic ? 1.0 : -view_position.z;
	vec2 pixel = 2.0 * depth / (abs(vec2(projection[0][0], projection[1][1])) * viewport);
	vec3 ray = view_to_coast * (orthographic ? vec3(0.0, 0.0, -1.0) : normalize(view_position));
	const float MIN_RAY_ELEVATION = 0.01;
	float vertical = max(abs(ray.y), MIN_RAY_ELEVATION) * (ray.y < 0.0 ? -1.0 : 1.0);
	vec2 horizontal = ray.xz / vertical;
	vec3 right = view_to_coast[0], up = view_to_coast[1];
	// Project adjacent rays onto the local water plane so neighbouring triangles share the same filter.
	return mat2(pixel.x * (right.xz - right.y * horizontal), pixel.y * (up.y * horizontal - up.xz));
}

HillMeshTangents ocean_mesh_tangents() {
	if (!hill_surface_active || (hill_projection.z == 0.0 && all(equal(hill_orbit_response, vec4(0.0)))))
		return HillMeshTangents(mesh_slopes, mesh_inverse_map, vec4(mesh_short.xyz, mesh_crests.z));
	return hill_mesh_tangents_projected(water_position.xz, mat2(hill_orbit_response.xy, hill_orbit_response.zw),
			hill_face.yz, hill_projection, mesh_slopes, mesh_inverse_map, mesh_short.xyz, mesh_crests.z);
}

float offshore_footprint_expansion(vec3 ray, vec2 slope) {
	const float MIN_FACING_COSINE = 0.10;
	const float MAX_EXPANSION = 3.0;
	// A pixel spans more water on a wave face that turns away from the eye.
	float facing = abs(dot(ray, normalize(sea_slope_vector(slope))));
	return clamp(abs(ray.y) / max(facing, MIN_FACING_COSINE), 1.0, MAX_EXPANSION);
}

vec4 resolve_crest_shading(vec2 parcel, vec3 ray, float optical_weight, vec2 wave_gains, mat3 wind_gains, vec2 swell_gradient,
		inout mat2 gradient, inout float pixel_m, out vec2 crest_slope, inout FftOpticalSlopes cache) {
	const float CREST_FOOTPRINT_PIXELS = 1.5;
	float height_scale = max(0.001, wave_scale);
	float height_m = crest_height * height_scale;
	vec4 crest = vec4(height_m, max(mesh_short.z, height_m), mesh_short.w, crest_compression);
	crest_slope = swell_gradient;
	if (optical_weight > 0.0) {
		float footprint = mix(1.0, CREST_FOOTPRINT_PIXELS, optical_weight);
		gradient *= footprint;
		pixel_m *= footprint;
		vec2 sampled_slope;
		crest = mix(crest, offshore_crest_form(parcel, pixel_m, wave_gains, wind_gains, sampled_slope, cache), optical_weight);
		crest_slope = mix(crest_slope, sampled_slope, optical_weight);
		float expansion = mix(1.0, offshore_footprint_expansion(ray, sampled_slope + hill_face.yz), optical_weight);
		gradient *= expansion;
		pixel_m *= expansion;
	}
	return vec4(crest.x / height_scale, crest.yzw);
}

struct WaveletInkFootprint {
	vec2 heading;
	vec2 phase_gradient;
	float slope_rms;
	float height_rms;
	float strength;
};

WaveletInkFootprint ocean_wavelet_footprint() {
	float wind = min(1.0, wind_ripple_amplitude(sea_wind_speed_mps, ripple_gain, anomaly));
	float strength = wavelet_ink_strength * wind;
	if (strength <= 0.0) return WaveletInkFootprint(vec2(0.0), vec2(0.0), 1.0, 0.0, 0.0);
	vec2 heading = wavelet_ink_heading();
	vec2 band_heights = fft_band_gains().zw * fft_band_contributions.zw;
	vec2 band_slopes = band_heights * (TAU / fft_detail_scale_m.zw);
	float rms = max(0.055, length(band_slopes));
	float phase = dot(mesh_short.xy, heading) / rms;
	// Preserve the atlas footprint across the near/deep branch and across foam or swirl boundaries.
	return WaveletInkFootprint(heading, vec2(dFdx(phase), dFdy(phase)), rms, length(band_heights), strength);
}

vec2 wavelet_ink_coverage(vec2 parcel, mat2 parcel_grad, float pixel_m, float range_m, float column_m,
		vec3 short_form, WaveletInkFootprint ink) {
	if (ink.strength <= 0.0 || range_m >= INK_VIEW_RANGE_M.y || pixel_m >= INK_PIXEL_RANGE_M.y || column_m <= 0.18) return vec2(0.0);
	float phase = dot(short_form.xy, ink.heading) / ink.slope_rms;
	float elevation = short_form.z / max(0.008, ink.height_rms);
	float crest = smoothstep(-0.12, 0.65, elevation) * smoothstep(0.0, 0.25, abs(elevation) + abs(phase));
	crest *= smoothstep(0.001, 0.008, ink.height_rms);
	float resolved = (1.0 - smoothstep(INK_PIXEL_RANGE_M.x, INK_PIXEL_RANGE_M.y, pixel_m))
			* (1.0 - smoothstep(INK_VIEW_RANGE_M.x, INK_VIEW_RANGE_M.y, range_m));
	float cover = ink.strength * crest * resolved * smoothstep(0.18, 0.75, column_m);
	if (cover <= 0.0) return vec2(0.0);
	return cover * wavelet_brush_stamp(parcel, parcel_grad, ink.heading, phase, ink.phase_gradient);
}

void fragment() {
	const float km_per_metre = 0.001;
	vec3 eye_to_surface = world_surface - CAMERA_POSITION_WORLD;
	float view_range = length(eye_to_surface);
	float view_range_km = view_range * km_per_metre;
	bool hill_analysis = hill_view_mode >= 3;
	bool voyage_air = maritime_far_sea_enabled && FRONT_FACING && !hill_analysis;
	float handoff = 0.0;
	if (voyage_air) {
		vec2 far_plane = INV_PROJECTION_MATRIX[2].zw * CLIP_SPACE_FAR + INV_PROJECTION_MATRIX[3].zw;
		float far_km = -far_plane.x * km_per_metre / far_plane.y;
		float sea_km;
		if (PROJECTION_MATRIX[3][3] == 1.0 || far_km >= MARITIME_SEA_HANDOFF_KM.y) {
			float weight = maritime_far_sea_weight(view_range_km);
			if (weight > 0.0 && (PROJECTION_MATRIX[3][3] == 1.0
					|| maritime_sea_hit(CAMERA_POSITION_WORLD * km_per_metre, eye_to_surface / view_range, sea_km))) {
				handoff = weight;
			}
		} else {
			float depth_fraction = -VERTEX.z * km_per_metre / far_km;
			float weight = smoothstep(MARITIME_SEA_CLIP_HANDOFF.x, MARITIME_SEA_CLIP_HANDOFF.y, depth_fraction);
			// An opaque object behind the waves still needs water over it instead of a sky blend.
			if (weight > 0.0 && textureLod(terrain_depth, SCREEN_UV, 0.0).r == 0.0
					&& maritime_sea_hit(CAMERA_POSITION_WORLD * km_per_metre, eye_to_surface / view_range, sea_km)) {
				handoff = weight;
			}
		}
	}
	if (handoff >= 1.0) { discard; }

	HillMeshTangents face_geom = ocean_mesh_tangents();
	vec4 face_slopes = face_geom.slopes;
	vec2 surface_gradient = face_slopes.zw;
	inverse_surface_map = face_geom.inverse_map;
	face_wave = face_geom.short_and_compression;
	LaunchWaterline launch = sample_launch_waterline(world_surface, LAUNCH_CONTACT_REACH_M);
	if (launch.clipped) discard;
	if (hidden_by_view_medium(CAMERA_POSITION_WORLD, SCREEN_UV, FRONT_FACING)) discard;
	float connected = tide_pool_ocean_alpha(water_position.xz, water_position.y);
	if (hidden_by_tide_pool(connected)) discard;
	vec3 sightline = normalize(eye_to_surface);
	mat3 model = mat3(MODEL_MATRIX);
	vec3 geometric_normal = normalize(model * sea_slope_vector(surface_gradient));
	vec2 parcel = water_position.xz - orbital_sweep;
	mat3 surface_gains = FFT_NOMINAL_WIND_GAINS;
	float capillary_gain = 1.0;
	if ((sea_surface_mask & SEA_SURFACE_PHYSICAL) != 0) {
		SeaSurfaceWaves surface_waves = sea_surface_waves(parcel);
		surface_gains = sea_surface_wind_gains(surface_waves);
		capillary_gain = sea_surface_capillary_gain(surface_waves);
	}
	vec3 wind_gains = vec3(surface_gains[0].x, surface_gains[1].x, surface_gains[2].x);
	vec2 parcel_dx = dFdx(parcel), parcel_dy = dFdy(parcel);
	WaveletInkFootprint ink_filter = ocean_wavelet_footprint();
	float pixel_span = sqrt(max(dot(parcel_dx, parcel_dx), dot(parcel_dy, parcel_dy)));
	mat2 offshore_grad = ocean_projected_footprint(VERTEX, transpose(model) * mat3(INV_VIEW_MATRIX), PROJECTION_MATRIX, VIEWPORT_SIZE);
	float offshore_pixel = sqrt(max(dot(offshore_grad[0], offshore_grad[0]), dot(offshore_grad[1], offshore_grad[1])));
	float shelf_coverage;
	vec3 sounding = water_sounding(water_position.xz, shelf_coverage);
	bool obstacle_active = voyage_obstacle_active();
	vec4 obstacle_water = obstacle_active ? voyage_obstacle_sample(voyage_obstacle_chart(water_position.xz)) : vec4(0.0);
	const vec3 OBSTACLE_SHADOW_TRANSMISSION = vec3(0.22, 0.37, 0.46);
	vec3 transmission_tint = mix(vec3(1.0), OBSTACLE_SHADOW_TRANSMISSION, obstacle_water.g);
	float column_m = water_position.y - sounding.z;
	float optical_weight = FRONT_FACING ? offshore_optical_weight(column_m) : 0.0;
	vec4 obstacle_wave = vec4(0.0);
	if (obstacle_active && optical_weight > 0.0) {
		obstacle_wave = all(equal(parcel, water_position.xz)) ? obstacle_water : voyage_obstacle_sample(voyage_obstacle_chart(parcel));
	}
	// The reconstructed FFT lacks the narrow reflected crest that is already in the mesh tangents.
	optical_weight *= 1.0 - smoothstep(0.02, 0.25, obstacle_wave.a);
	vec2 wave_gains = optical_weight > 0.0 ? offshore_wave_gains(parcel) * (1.0 - obstacle_wave.r) : vec2(1.0);
	vec3 view_ray = PROJECTION_MATRIX[3][3] == 1.0 ? -INV_VIEW_MATRIX[2].xyz : sightline;
	vec2 crest_slope;
	FftOpticalSlopes slope_cache = unused_fft_slopes();
	vec4 crest = resolve_crest_shading(parcel, transpose(model) * view_ray, optical_weight, wave_gains, surface_gains,
			face_slopes.xy, offshore_grad, offshore_pixel, crest_slope, slope_cache);
	vec2 swell_gradient = crest_slope;
	face_wave.zw = crest.xw;
	WhirlpoolOptics wp_opt = empty_whirlpool_optics();
	RogueWaveOptics rw_opt = empty_rogue_wave_optics();
	if (FRONT_FACING && !hill_analysis && anomaly < 1.0) {
		if (whirlpool_count > 0) wp_opt = sample_whirlpool_optics(water_position.xz, offshore_pixel, view_range);
		if (rogue_wave_count > 0) rw_opt = sample_rogue_wave_optics(water_position.xz, offshore_pixel, view_range);
		if (ring_wave_count > 0) add_ring_wave_optics(parcel, offshore_pixel, rw_opt);
	}
	float coast_surf = FRONT_FACING ? voyage_coast_surf_foam(shelf_coverage, column_m, obstacle_water, view_range, offshore_pixel) : 0.0;
	float obstacle_foam_keep = voyage_offshore_foam_keep(obstacle_water);
	vec2 offshore_foam = vec2(0.0);
	if (FRONT_FACING && obstacle_foam_keep != 0.0 && whitecap_strength != 0.0 && anomaly < 1.0) {
		float crest_film = ordinary_crest_foam(column_m, offshore_pixel, crest.yz);
		offshore_foam = offshore_surface_foam_layers(water_position.xz, parcel + wp_opt.fft_warp_m * 0.55,
				offshore_grad, offshore_pixel, column_m, crest_film);
	}
	float offshore_film_coverage = max(offshore_foam.x * obstacle_foam_keep, coast_surf * 0.88);
	float offshore_bubble_cloud = offshore_foam.y * obstacle_foam_keep;
	const float SOLAR_SCATTER_DEPTH_M = 2.0;
	sea_column_light = FRONT_FACING ? vec4(transmission_tint * sea_lamp_column_scatter(sea_water_medium(squall, 0.0), column_m),
			transmission_tint.g * smoothstep(0.0, SOLAR_SCATTER_DEPTH_M, column_m)) : vec4(0.0);
	vec3 offshore_face = vec3(0.0);
	vec4 optical_band_scale = mix(OPTICAL_FAIR_BAND_SLOPE, OPTICAL_SQUALL_BAND_SLOPE, squall);
	float short_optical_keep = dot(optical_band_scale.zw, OPTICAL_SHORT_MESH_BAND_WEIGHTS);
	if (FRONT_FACING && column_m > OFFSHORE_OPTICS_DEPTH_M.x) {
		OffshoreFftFootprint slope_footprint = offshore_fft_footprint(offshore_grad, offshore_pixel);
		vec2 fft_parcel = parcel + wp_opt.fft_warp_m;
		if (any(notEqual(fft_parcel, parcel))) slope_cache.mask = 0u;
		if (optical_weight < 1.0) offshore_face = offshore_fft_face(fft_parcel, slope_footprint, column_m, view_range,
				wind_gains * optical_band_scale.yzw, slope_cache);
		if (optical_weight > 0.0) {
			float grid_span = swell_grid_span_at(parcel);
			WhirlpoolSurface wp_surf = sample_whirlpool_surface(parcel, grid_span);
			vec4 breaking_wave = sample_breaking_wave_surface(parcel, grid_span);
			vec4 amplitude = fft_band_gains() * (wave_gains.x * wp_surf.ambient_gain * breaking_wave.w) * vec4(1.0, wind_gains) * optical_band_scale;
			if (amplitude.x > 0.0) amplitude.x *= offshore_swell_transmission(parcel);
			vec3 optics = filtered_fft_optics_cached(fft_parcel, slope_footprint, view_range, 1.0, amplitude, slope_cache);
			// Replace the interpolated spectral slope with the projected pixel's resolved slope.
			optics.xy += hill_face.yz + wp_surf.gradient + breaking_wave.yz - surface_gradient;
			if ((sea_surface_mask & SEA_SURFACE_FOOTPRINT) != 0)
				optics.xy += sea_surface_ring(parcel, grid_span).yz;
			offshore_face = mix(offshore_face, optics, optical_weight);
		}
	}
	if (FRONT_FACING && optical_weight < 1.0 && anomaly < 1.0) {
		float calm_mesh_short = (1.0 - optical_weight) * smoothstep(1.5, 6.0, column_m);
		offshore_face.xy -= short_wave_slope * ((1.0 - short_optical_keep) * calm_mesh_short);
	}
	if (wp_opt.activity > 0.0) offshore_face.xy += wp_opt.ridge_slope;
	if (rw_opt.activity > 0.0) {
		offshore_face.xy += rw_opt.ripple_slope;
		offshore_face.z += rw_opt.ripple_variance;
	}
	float calm_ripple_keep = 1.0 - wp_opt.swirl_weight;
	if (FRONT_FACING && anomaly < 1.0 && capillary_gain > 0.0 && calm_ripple_keep > 0.001)
		offshore_face += calm_short_ripple_face(parcel, offshore_grad, short_wave_slope, wave_clock, column_m)
				* vec3(vec2(capillary_gain * calm_ripple_keep), capillary_gain * capillary_gain * calm_ripple_keep * calm_ripple_keep);
	float macro_variance = offshore_face.z + mix(sea_pixel_slope_variance(mesh_slopes.zw),
			sea_pixel_slope_variance(surface_gradient + offshore_face.xy), optical_weight);
	float wake_footprint = 0.0;
	float wake_water = 0.0;
	vec4 wake = vec4(0.0);
	float far_weight = voyage_far_surface_weight(view_range, column_m, FRONT_FACING);
	if (launch_wake_bounds.w > 0.0 || launch_bow.w > 0.0) {
		wake_footprint = length(fwidth(world_surface.xz));
		wake_water = smoothstep(WATER_EDGE_DEPTH_M, 0.40, column_m) * (1.0 - anomaly);
		if (FRONT_FACING && wake_water > 0.0) wake = sample_launch_wake(world_surface.xz, view_range) * wake_water;
		far_weight *= 1.0 - smoothstep(WAKE_DENSITY_CUTOFF, 0.20, max(wake.r, wake.g));
	}
	vec2 cloud_and_rain = sea_cloud_transmission_and_rain(world_surface);
	sea_sun_visibility = cloud_and_rain.x;
	float sea_rain_mask = cloud_and_rain.y;
	sea_wall_skylight = wall_sky_transmission(world_surface.xz * 0.001);
	vec3 voyage_normal = far_weight > 0.0 ? normalize(model * sea_slope_vector(surface_gradient + offshore_face.xy)) : geometric_normal;
	mat2 foam_grad = mat2(mix(parcel_dx, offshore_grad[0], optical_weight), mix(parcel_dy, offshore_grad[1], optical_weight));
	bool macro_surface = hill_macro_only() || hill_analysis;
	VoyageDepthFace deep;
	// Keeping one call site avoids compiling the same deep-water shading into both LOD branches.
	if (!macro_surface && far_weight > 0.0) {
		deep.foam_core = shade_voyage_depth(sightline, voyage_normal, swell_gradient, view_range, macro_variance,
				vec2(offshore_film_coverage, offshore_bubble_cloud),
				foam_grad, mat3(VIEW_MATRIX), capillary_gain, transmission_tint, column_m, sea_rain_mask, wp_opt, rw_opt,
				deep.normal, deep.pigment, deep.emission, deep.roughness, deep.glint_variance);
	}
	float surface_coverage;
	if (macro_surface) {
		vec3 sky = voyage_deep_sky(reflect(sightline, geometric_normal), CAMERA_POSITION_WORLD, 0.13);
		vec3 deep = transmission_tint * hill_water_tint() * sea_volume_source(sea_water_medium(squall, 0.0), -sightline, water_sky_fill(), sea_sun_visibility);
		EMISSION = hill_analysis ? hill_analysis_color() : mix(deep, sky, sea_rough_fresnel(dot(geometric_normal, -sightline), 0.13, 1.0));
		ALBEDO = vec3(0.0);
		NORMAL = normalize(mat3(VIEW_MATRIX) * geometric_normal);
		ROUGHNESS = 0.13;
		METALLIC = 0.0;
		SPECULAR = 0.0;
		ALPHA = connected;
		sea_foam_light = vec2(0.0);
		sea_glint_variance = 0.0;
		surface_coverage = 0.0;
	} else if (far_weight >= 1.0) {
		NORMAL = deep.normal;
		ALBEDO = deep.pigment;
		EMISSION = deep.emission;
		ROUGHNESS = deep.roughness;
		sea_foam_light = vec2(deep.foam_core, 0.0);
		sea_glint_variance = deep.glint_variance;
		surface_coverage = max(max(deep.foam_core, offshore_film_coverage), max(wp_opt.foam_strands, rw_opt.foam_strands) * (1.0 - anomaly));
		METALLIC = 0.0;
		SPECULAR = sqrt(SEA_NORMAL_INCIDENCE_REFLECTANCE / 0.16);
		ALPHA = 1.0;
	} else {
		SeaFoamFootprint footprint = SeaFoamFootprint(foam_grad, optical_weight);
		SeaShoreFace shore = sample_shore_face(SCREEN_UV, VERTEX, sightline, geometric_normal, swell_gradient, sounding,
				view_range, INV_PROJECTION_MATRIX, VIEW_MATRIX, FRONT_FACING, footprint);
		if (FRONT_FACING) add_launch_contact(shore, launch, column_m, view_range);
		// The opaque offshore surface still contributes where the shore pass has zero coverage.
		if (shore.edge.opacity <= 0.0 && far_weight <= 0.0) discard;
		Whitewater whitewater = shore.whitewater;
		float wp_ambient_keep = 1.0 - wp_opt.ambient_foam_suppress * (1.0 - anomaly);
		whitewater.surface_foam = max(whitewater.surface_foam, offshore_film_coverage) * wp_ambient_keep;
		whitewater.aerated_core *= wp_ambient_keep;
		whitewater.submerged_foam = max(whitewater.submerged_foam, offshore_bubble_cloud * 0.65) * wp_ambient_keep;
		whitewater.entrained_air = max(whitewater.entrained_air, 0.72 * offshore_bubble_cloud * wp_ambient_keep);
		if (FRONT_FACING && coast_surf > 0.0) {
			add_breaker_core(whitewater, coast_surf);
			whitewater.entrained_air = max(whitewater.entrained_air, 0.50 * coast_surf);
		}
		if (FRONT_FACING && launch.deck_access >= LAUNCH_DECK_CONNECTED) {
			float advancing_foam = (1.0 - smoothstep(LAUNCH_DECK_CONNECTED, 0.77, launch.deck_access)) * 0.26;
			add_breaker_core(whitewater, advancing_foam);
		}
		add_launch_wake(whitewater, wake.rg, world_surface.xz, wake_footprint);
		if (wp_opt.activity > 0.0) {
			whitewater.surface_foam = max(whitewater.surface_foam, wp_opt.foam_strands);
			add_breaker_core(whitewater, wp_opt.foam_core);
			whitewater.entrained_air = max(whitewater.entrained_air, wp_opt.entrained_air);
			whitewater.submerged_foam = max(whitewater.submerged_foam, wp_opt.turquoise_scatter * 0.16 * (1.0 - wp_opt.bowl_occlusion));
		}
		if (rw_opt.activity > 0.0) {
			whitewater.surface_foam = max(whitewater.surface_foam, rw_opt.foam_strands);
			add_breaker_core(whitewater, rw_opt.foam_core);
			whitewater.entrained_air = max(whitewater.entrained_air, rw_opt.entrained_air);
			whitewater.submerged_foam = max(whitewater.submerged_foam, rw_opt.crest_glow * 0.22);
		}
		float foam = whitewater.surface_foam;
		float ink_gain = capillary_gain * (1.0 - wp_opt.swirl_weight);
		vec2 wavelet_ink = vec2(0.0);
		if (FRONT_FACING && ink_gain > 0.0 && foam < 0.50 && connected > 0.0) {
			wavelet_ink = ink_gain * wavelet_ink_coverage(parcel, mat2(parcel_dx, parcel_dy), pixel_span,
					view_range, column_m, vec3(short_wave_slope, mesh_short.z), ink_filter);
		}
		wavelet_ink *= (1.0 - smoothstep(0.025, 0.50, foam)) * connected;
		surface_coverage = foam;
		float reflection_cover = foam_reflection_cover(foam, view_range);
		if (FRONT_FACING) shore.lap_slope += coastal_returns(water_position.xz, wave_clock, pixel_span).xy;
		vec2 ink_relief = dot(wavelet_ink, vec2(0.43, 0.20)) * short_wave_slope;
		vec2 wind_slope;
		float glint_variance;
		vec3 world_normal = sea_normal_with_shore_ripples(surface_gradient, foam, reflection_cover, macro_variance,
				offshore_face.xy + ink_relief, column_m, shore.lap_slope, FRONT_FACING, model, capillary_gain, wp_opt,
				ROUGHNESS, glint_variance, wind_slope);
		sea_glint_variance = glint_variance;
		ROUGHNESS = min(1.0, ROUGHNESS * (1.0 - 0.10 * wavelet_ink.x + 0.07 * wavelet_ink.y));
		if (FRONT_FACING) {
			ROUGHNESS = sea_rain_roughness(ROUGHNESS, sea_rain_mask, foam);
		}
		if (FRONT_FACING && wake_water > 0.0 && (launch_bow.w > 0.0 || wake.r > 0.0)) {
			vec2 slope = launch_bow_slope(world_surface.xz, wake_footprint) * wake_water + wake.ba * 0.18;
			world_normal = launch_wake_normal(world_normal, slope * (1.0 - 0.70 * foam));
		}
		if (FRONT_FACING) world_normal = sanitize_sea_normal(world_normal, -sightline);
		NORMAL = normalize(mat3(VIEW_MATRIX) * world_normal);
		METALLIC = anomaly * 0.185 * (1.0 - foam);
		SPECULAR = sqrt(SEA_NORMAL_INCIDENCE_REFLECTANCE / 0.16);
		sea_foam_light = vec2(whitewater.aerated_core, whitewater.sun_occlusion);
		if (FRONT_FACING) {
			vec3 eye_view = PROJECTION_MATRIX[3][3] == 1.0 ? vec3(0.0, 0.0, 1.0) : VIEW;
			SeaRefractionView eye = SeaRefractionView(SCREEN_UV, VERTEX, eye_view, VIEW_MATRIX[1].xyz,
					PROJECTION_MATRIX, INV_PROJECTION_MATRIX, INV_VIEW_MATRIX);
			shade_upper_face(eye, sightline, world_normal, geometric_normal, swell_gradient, mat3(VIEW_MATRIX), sounding, vec2(view_range, shore.path_m),
					shore.edge, connected, whitewater, vec2(reflection_cover, ROUGHNESS), obstacle_water.b, transmission_tint, ALBEDO, EMISSION);
			if (wp_opt.activity > 0.0) {
				float pit_light = mix(1.0, 0.11, wp_opt.bowl_occlusion * (1.0 - anomaly));
				EMISSION *= mix(1.0, pit_light, 1.0 - 0.84 * foam);
				ALBEDO *= mix(1.0, 0.72, wp_opt.bowl_occlusion * (1.0 - anomaly));
				EMISSION += whirlpool_turquoise_radiance(wp_opt, water_column_skylight(), sun_through_wave(), squall, foam) * (1.0 - anomaly);
			}
			if (rw_opt.crest_glow > 0.0) {
				EMISSION += ring_wave_crest_radiance(rw_opt, water_column_skylight(), sun_through_wave(), squall, foam) * (1.0 - anomaly);
			}
			float near_ripple_tone = wind_ripple_tone(wind_slope, ocean_wind, foam);
			if (wp_opt.swirl_weight > 0.0) {
				near_ripple_tone = mix(near_ripple_tone, wind_ripple_tone(wp_opt.water_ripple_slope, wp_opt.swirl_dir, foam), wp_opt.swirl_weight);
			}
			EMISSION *= near_ripple_tone;
			EMISSION *= vec3(1.0) - vec3(0.46, 0.34, 0.25) * wavelet_ink.y;
			EMISSION += (0.22 * EMISSION + 0.055 * water_sky_fill()) * wavelet_ink.x;
			if (sea_rain_mask > 0.001) {
				vec3 mist_color = sea_rain_foot_mist_color(water_sky_fill(), sea_scatter_irradiance.rgb,
						sea_incident_solar_transmission(sun_through_wave()), aurora_ambient, sea_wall_skylight / cloud_wall_light_carriers.z);
				apply_sea_rain_foot_mist(sea_rain_mask, dot(world_normal, -sightline), foam, mist_color, ALBEDO, EMISSION);
			}
			ALPHA = shore.edge.opacity;
		} else {
			ALBEDO = vec3(0.0);
			SPECULAR = 0.0;
			EMISSION = shade_lower_face(world_normal, sightline, sounding.xy);
			ALPHA = shore.edge.opacity;
		}
		if (far_weight > 0.0) {
			blend_voyage_distance_lod(deep, offshore_film_coverage, far_weight,
					NORMAL, ALBEDO, EMISSION, ROUGHNESS, METALLIC, ALPHA, sea_foam_light, surface_coverage);
			sea_glint_variance = mix(sea_glint_variance, deep.glint_variance, far_weight);
		}
		apply_pool_cover(connected, ALBEDO, EMISSION, SPECULAR, ALPHA);
	}
	float live_surface = FRONT_FACING && !hill_analysis ? sea_reference_optics * (1.0 - anomaly) : 0.0;
	if (FRONT_FACING && !hill_analysis && !hill_macro_only()) {
		float biolum_ndotv = clamp(dot(NORMAL, VIEW), 0.0, 1.0);
		EMISSION += ocean_bioluminescence_radiance(water_position.xz, surface_coverage, sea_foam_light.x,
				wake.rg, crest_compression, shaded_crest_height, surface_gradient, biolum_ndotv, view_range, pixel_span);
	}
	sea_open_face = live_surface * (1.0 - surface_coverage);
	sea_sun_visibility = FRONT_FACING ? sun_through_wave() * mix(1.0, 0.10, wp_opt.bowl_occlusion * (1.0 - anomaly)) : sea_sun_visibility;
	float wet_edge = max(surface_coverage, 0.20 * sea_thin_crest(shaded_crest_height, crest_compression));
	sea_near_rim = transmission_tint.g * live_surface * wet_edge * (1.0 - smoothstep(4.0, 20.0, view_range));
	if (voyage_air) {
		const float minimum_view_depth_m = 0.01;
		// The curved background already contains distant water along the ray.
		ALPHA *= 1.0 - handoff;
		if (maritime_visibility_profile.w > 0.0 && -VERTEX.z * km_per_metre > maritime_native_fog_km) {
			float native_end_km = maritime_native_fog_km * view_range / max(-VERTEX.z, minimum_view_depth_m);
			vec4 air = maritime_view_air(CAMERA_POSITION_WORLD * km_per_metre, sightline, view_range_km, native_end_km);
			ALBEDO *= air.a;
			SPECULAR *= air.a;
			EMISSION = EMISSION * air.a + air.rgb;
		}
	}
}
