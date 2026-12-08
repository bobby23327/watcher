shader_type spatial;
render_mode cull_disabled, depth_draw_always, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/ocean_common.gdshaderinc"
#include "res://world/weather/launch_waterline.gdshaderinc"
#include "res://world/weather/launch_wake.gdshaderinc"
#include "res://world/weather/sea_sky_occlusion.gdshaderinc"
#include "res://world/weather/foam_transport_sampling.gdshaderinc"
#include "res://world/weather/contact_foam.gdshaderinc"
#include "res://world/weather/submersion/coastal_optics.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_swash.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_return.gdshaderinc"
#include "res://world/weather/shore_impact/rock_lapping.gdshaderinc"
#include "res://world/weather/wavelet_ink.gdshaderinc"
#include "res://world/weather/ocean_vertex.gdshaderinc"
#include "res://world/weather/ocean_far_surface.gdshaderinc"

instance uniform vec4 split_eye = vec4(0.0);
instance uniform vec4 split_depths = vec4(0.0);
const vec3 SURVEYED_SAND_ALBEDO = vec3(0.21, 0.225, 0.14);
const vec3 SURVEYED_ROCK_ALBEDO = vec3(0.040, 0.082, 0.078);
const float SURVEYED_BED_SUN_GAIN = 0.24;
const float SUBMERGED_MIN_FOOTPRINT_TEXELS = 4.0;
const float THIN_FILM_COVERAGE = 0.22;
const vec2 BACKWASH_DILUTION_DEPTH_M = vec2(0.32, 1.55);
const vec2 THIN_FILM_THRESHOLD = vec2(1.16, 0.30);
const float AIR_TO_WATER_IOR = 1.0 / 1.333;
const vec2 FINE_WEB_DRIFT_MPS = vec2(0.23, 0.063);
const float FOAM_SHADOW_STEP_M = 0.042;
const float DRAINAGE_CYCLE_S = 3.7;
const vec2 SHORE_CONTACT_FOAM_RANGE = vec2(0.02, 0.32);
const float PLUNGING_SHOULDER_AERATION = 0.46;
const vec2 WET_FOAM_RANGE_M = vec2(12.0, 28.0);
const vec2 WET_FOAM_COVERAGE_RANGE = vec2(0.22, 0.65);
const float WET_FOAM_REFLECTANCE_FRACTION = 0.68;
const vec2 FRESH_FOAM_BREAKING_RANGE = vec2(0.16, 0.92);
const float BREAKER_FOOTPRINT_OFFSET = 0.28867513;
#include "res://world/weather/ocean_refraction.gdshaderinc"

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

void vertex() {
	#include "res://world/weather/ocean_vertex_stage.gdshaderinc"
	if (!skip) {
		VERTEX = water_position - vec3(0.0, surface.position_and_drop.w, 0.0);
	}
	world_surface = ocean_world_vertex(MODEL_MATRIX, VERTEX);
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

float fresh_foam_weight(float breaker) {
	return smoothstep(FRESH_FOAM_BREAKING_RANGE.x, FRESH_FOAM_BREAKING_RANGE.y, breaker);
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

float foam_reflection_cover(float foam, float view_range) {
	float close = 1.0 - smoothstep(WET_FOAM_RANGE_M.x, WET_FOAM_RANGE_M.y, view_range);
	float thin = 1.0 - smoothstep(WET_FOAM_COVERAGE_RANGE.x, WET_FOAM_COVERAGE_RANGE.y, foam);
	return foam * (1.0 - WET_FOAM_REFLECTANCE_FRACTION * close * thin);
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
	if (split_eye.w == 0.0 || distance(split_eye.xyz, eye) >= 0.001) return false;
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

float voyage_far_surface_weight(float view_range, float column, bool front) {
	const vec2 DETAIL_FADE_METERS = vec2(36.0, 88.0);
	const vec2 ANOMALY_FADE = vec2(0.0, 0.10);
	if (!voyage_open_water || !front) return 0.0;
	return smoothstep(DETAIL_FADE_METERS.x, DETAIL_FADE_METERS.y, view_range)
			* smoothstep(OFFSHORE_OPTICS_DEPTH_M.x, OFFSHORE_OPTICS_DEPTH_M.y, column)
			* (1.0 - smoothstep(ANOMALY_FADE.x, ANOMALY_FADE.y, anomaly));
}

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
	bool surface_front = FRONT_FACING;
	#include "res://world/weather/ocean_fragment_optics.gdshaderinc"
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
	bool macro_surface = hill_macro_only() || hill_analysis;
	#include "res://world/weather/ocean_fragment_depth.gdshaderinc"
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
		#include "res://world/weather/ocean_fragment_depth_outputs.gdshaderinc"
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
	vec2 surface_wake = wake.rg;
	#include "res://world/weather/ocean_fragment_light_outputs.gdshaderinc"
	if (voyage_air) {
		// The curved background already contains distant water along the ray.
		ALPHA *= 1.0 - handoff;
		apply_ocean_view_air(CAMERA_POSITION_WORLD, sightline, view_range, view_range_km, -VERTEX.z,
				ALBEDO, SPECULAR, EMISSION);
	}
}
