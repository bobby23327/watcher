shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/lighting/skylight/terrain_skylight.gdshaderinc"
#include "res://world/ecology/north_sea_sand.gdshaderinc"

global uniform sampler2D littoral_sand_fine : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_sand_shingle : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_sand_silt : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_sand_strand : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_shell_paint : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_basalt_paint : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
global uniform sampler2D littoral_salt_paint : source_color, repeat_enable, filter_linear_mipmap_anisotropic;

uniform sampler2D sand_ripple_normal : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D turf_detail : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D turf_slope : repeat_enable, filter_linear_mipmap_anisotropic;

uniform float tide_level = 0.0;
uniform vec4 dry_shell_sand : source_color = vec4(0.805, 0.794, 0.752, 1.0);
uniform vec4 damp_washed_sand : source_color = vec4(0.585, 0.588, 0.572, 1.0);
uniform vec4 wet_swash_sand : source_color = vec4(0.435, 0.462, 0.474, 1.0);
uniform vec4 submerged_silt : source_color = vec4(0.365, 0.435, 0.428, 1.0);
uniform vec4 dark_outcrop_rock : source_color = vec4(0.345, 0.376, 0.392, 1.0);
uniform vec4 pale_outcrop_rock : source_color = vec4(0.595, 0.608, 0.585, 1.0);
uniform vec4 upland_marram_soil : source_color = vec4(0.650, 0.634, 0.562, 1.0);
uniform vec4 upland_marram_turf : source_color = vec4(0.395, 0.455, 0.305, 1.0);
uniform vec4 wrack_kelp_stain : source_color = vec4(0.225, 0.215, 0.160, 1.0);

const mat2 BEACH_TURN = mat2(vec2(0.894, 0.448), vec2(-0.448, 0.894));
const mat2 SHINGLE_ALIGN = mat2(vec2(0.610, -0.792), vec2(0.792, 0.610));
const mat2 DUNE_TURF_ROT = mat2(vec2(0.80, 0.60), vec2(-0.60, 0.80));
const float DUNE_TURF_TILE_M = 1.75;
const float DUNE_TURF_SLOPE_GAIN = 0.74;
const vec3 DEEP_ABYSS_SEABED = vec3(0.042, 0.072, 0.088);
const vec2 DEEP_SEABED_FADE_M = vec2(6.0, 34.0);

varying vec3 shoal_local;
varying vec3 shoal_world_normal;
varying float shoal_elevation;

struct ShoalWetness {
	float submerged;
	float swash_mirror;
	float damp;
	float recede_foam;
};

struct ShoalTurfSample {
	vec3 albedo;
	vec2 slope;
	float cover;
	float roughness;
};

struct ShoalRockSample {
	vec3 albedo;
	float roughness;
	float relief;
};

float shoal_hash(vec2 cell) {
	vec3 p = fract(cell.xyx * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float shoal_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 t = smoothstep(vec2(0.0), vec2(1.0), fract(p));
	float lo = mix(shoal_hash(cell), shoal_hash(cell + vec2(1.0, 0.0)), t.x);
	float hi = mix(shoal_hash(cell + vec2(0.0, 1.0)), shoal_hash(cell + vec2(1.0, 1.0)), t.x);
	return mix(lo, hi, t.y);
}

vec3 shoal_triplanar(sampler2D tile, vec3 p, vec3 weights, vec3 dx, vec3 dy) {
	vec3 load = vec3(0.0);
	if (weights.x > 0.005) { load += weights.x * textureGrad(tile, p.zy, dx.zy, dy.zy).rgb; }
	if (weights.y > 0.005) { load += weights.y * textureGrad(tile, p.xz, dx.xz, dy.xz).rgb; }
	if (weights.z > 0.005) { load += weights.z * textureGrad(tile, p.xy, dx.xy, dy.xy).rgb; }
	return load;
}

vec3 shoal_fracture_normal(vec3 n_view, vec3 pos_view, float relief, float weight) {
	vec3 dx = dFdx(pos_view);
	vec3 dy = dFdy(pos_view);
	vec3 plane = cross(dx, dy);
	float area = dot(plane, n_view);
	vec2 rise = vec2(dFdx(relief), dFdy(relief));
	if (weight <= 0.005 || abs(area) < 0.000001) { return n_view; }
	vec3 facet = normalize(plane) * sign(area);
	vec3 slope = (cross(dy, n_view) * rise.x + cross(n_view, dx) * rise.y) / area;
	vec3 rocky = normalize(mix(n_view, facet, 0.18) - slope / max(1.0, length(slope) * 2.8));
	return normalize(mix(n_view, rocky, weight));
}

ShoalWetness shoal_tidal_state(vec2 p, float elevation, float face_up, float runnel, float flow, float gravel, float rock) {
	float rel_h = elevation - tide_level;
	float jitter = 0.12 * sin(p.x * 0.37 + p.y * 0.29) + 0.11 * (flow - 0.5);
	float submerged = 1.0 - smoothstep(-0.55, -0.02, rel_h);
	float swash = 1.0 - smoothstep(-0.04, 0.26, rel_h + jitter * 0.72);
	// Tidal runnel troughs retain a thin mirror water sheet well into low tide.
	float runnel_film = runnel * (1.0 - smoothstep(0.08, 1.40, rel_h)) * smoothstep(0.58, 0.92, face_up);
	float swash_mirror = clamp(max(swash, runnel_film * 0.94), 0.0, 1.0);
	float capillary = 1.0 - smoothstep(0.22, 0.88, rel_h + jitter * 1.05);
	float runnel_damp = runnel * 0.74 * (1.0 - smoothstep(0.32, 2.20, rel_h));
	float damp = clamp(max(max(capillary, swash_mirror), runnel_damp), 0.0, 1.0);
	float recede_foam = north_sea_recede_foam(p, rel_h, jitter, flow, gravel, face_up) * (1.0 - rock);
	return ShoalWetness(submerged, swash_mirror, damp, recede_foam);
}

vec3 shoal_beach_pigment(vec2 sand_uv, vec2 dx, vec2 dy, float shingle_mask, float silt_mask) {
	vec3 paint = textureGrad(littoral_sand_fine, sand_uv * 0.85, dx * 0.85, dy * 0.85).rgb;
	if (shingle_mask > 0.005) {
		vec2 shingle_uv = SHINGLE_ALIGN * sand_uv * 1.44 + vec2(0.31, 0.17);
		vec3 chips = textureGrad(littoral_sand_shingle, shingle_uv, SHINGLE_ALIGN * dx * 1.44, SHINGLE_ALIGN * dy * 1.44).rgb;
		paint = mix(paint, chips, shingle_mask * 0.74);
	}
	if (silt_mask > 0.005) {
		vec3 silt_tex = textureGrad(littoral_sand_silt, sand_uv * 0.68 + vec2(0.18), dx * 0.68, dy * 0.68).rgb;
		paint = mix(paint, silt_tex, silt_mask * 0.72);
	}
	return paint;
}

ShoalTurfSample shoal_dune_turf(vec2 p, float upland_zone, float macro_drift, float flow, float strata, float gravel) {
	vec2 drift = vec2(shoal_noise(p * 0.42), shoal_noise(p * 0.38 + vec2(8.3, 2.1))) - 0.5;
	vec2 uv1 = (p + 0.55 * drift) / DUNE_TURF_TILE_M;
	// Incommensurate secondary scale (0.63x) eliminates mid-range tile striping across wide dune crowns.
	vec2 uv2 = DUNE_TURF_ROT * (uv1 * 0.63) + vec2(0.38, 0.72);
	vec2 dx1 = dFdx(uv1), dy1 = dFdy(uv1);
	vec2 dx2 = dFdx(uv2), dy2 = dFdy(uv2);
	if (upland_zone <= 0.05) {
		return ShoalTurfSample(vec3(0.0), vec2(0.0), 0.0, 0.90);
	}
	float weathering = 0.58 * flow + 0.24 * macro_drift + 0.18 * gravel;
	float tile_blend = smoothstep(0.26, 0.74, weathering);
	vec4 cover = mix(textureGrad(turf_detail, uv1, dx1, dy1), textureGrad(turf_detail, uv2, dx2, dy2), tile_blend);
	vec2 s1 = textureGrad(turf_slope, uv1, dx1, dy1).rg * 2.0 - 1.0;
	vec2 s2 = transpose(DUNE_TURF_ROT) * (textureGrad(turf_slope, uv2, dx2, dy2).rg * 2.0 - 1.0);
	vec2 slope = mix(s1, s2, tile_blend);

	// Wild North Sea marram dunes: broad sweeping sandy-soil & sage meadow drifts softened by turf_detail fiber/straw relief.
	float meadow_drift = smoothstep(0.18, 0.80, macro_drift * 0.52 + flow * 0.32 + strata * 0.16);
	float dune_density = clamp(upland_zone * mix(0.58, 1.16, meadow_drift) + (cover.a - 0.5) * 0.18, 0.0, 1.0);
	float straw = smoothstep(0.12, 0.82, cover.g) * smoothstep(0.08, 0.52, dune_density);
	float moss_soft = mix(0.28, 0.92, smoothstep(0.12, 0.90, cover.r)) * smoothstep(0.26, 0.82, dune_density) * (0.45 + 0.55 * meadow_drift);
	float soil_bed = smoothstep(0.12, 0.68, dune_density) * (0.55 + 0.45 * meadow_drift);
	float total_cover = clamp(max(soil_bed * 0.82, max(moss_soft * 0.84, straw * 0.68)), 0.0, 1.0) * smoothstep(0.05, 0.28, upland_zone);

	vec3 sandy_humus = mix(dry_shell_sand.rgb * 0.92, upland_marram_soil.rgb * 0.94, 0.45 + 0.40 * soil_bed + 0.15 * cover.b);
	vec3 moss_col = mix(upland_marram_soil.rgb * 0.88, upland_marram_turf.rgb * 1.12, 0.52 + 0.42 * cover.b);
	vec3 straw_col = mix(vec3(0.46, 0.43, 0.31), vec3(0.66, 0.62, 0.47), cover.b);
	vec3 albedo = mix(mix(sandy_humus, moss_col, moss_soft * 0.78), straw_col, straw * 0.58) * (0.91 + 0.18 * weathering);
	float rough = mix(mix(0.86, 0.93, moss_soft), 0.96, straw);
	return ShoalTurfSample(albedo, slope * total_cover * 0.72, total_cover, rough);
}

float shoal_apply_strandline(vec2 p, vec2 sand_uv, vec2 sand_dx, vec2 sand_dy, float strand, float macro_drift,
		float flow, float gravel, inout vec3 albedo) {
	// Broad warped UV with macro drift modulation avoids tiled wrack stamp dots across long beaches.
	vec2 wrack_warp = vec2(sin(p.y * 0.19) * 0.28, cos(p.x * 0.17) * 0.28);
	vec2 strand_uv = (vec2(sand_uv.x + 0.32 * sand_uv.y, sand_uv.y - 0.18 * sand_uv.x) + wrack_warp) * 0.66;
	vec2 strand_dx = dFdx(strand_uv);
	vec2 strand_dy = dFdy(strand_uv);
	if (strand <= 0.005) { return 0.0; }
	vec2 shell_uv = (SHINGLE_ALIGN * sand_uv * 1.32 + vec2(0.31, 0.17)) * 0.92;
	vec3 strand_tex = textureGrad(littoral_sand_strand, strand_uv, strand_dx, strand_dy).rgb;
	vec3 shell_tex = textureGrad(littoral_shell_paint, shell_uv, SHINGLE_ALIGN * sand_dx * 1.22, SHINGLE_ALIGN * sand_dy * 1.22).rgb;
	float drift_cluster = smoothstep(0.24, 0.78, macro_drift * 0.56 + flow * 0.44);
	float strand_val = dot(strand_tex, NORTH_SEA_LUMA);
	float kelp = (1.0 - smoothstep(0.08, 0.24, strand_val)) * strand * (0.35 + 0.65 * drift_cluster);
	float shells = smoothstep(0.20, 0.48, dot(shell_tex, NORTH_SEA_LUMA)) * strand * (1.0 - kelp);
	// Prop-base & strandline contact halo embeds driftwood and buoys into moist settled sand and shell hash.
	float prop_contact = smoothstep(0.42, 0.92, strand);
	albedo *= 1.0 - 0.18 * prop_contact * (0.55 + 0.45 * (1.0 - flow));
	albedo *= 1.0 - 0.28 * strand * drift_cluster * (1.0 - smoothstep(0.10, 0.30, strand_val));
	albedo = mix(albedo, wrack_kelp_stain.rgb * (0.74 + 0.48 * gravel), kelp * 0.72);
	albedo = mix(albedo, mix(dry_shell_sand.rgb * NORTH_SEA_SHELL_HASH_TINT * 1.12, shell_tex, 0.48), shells * (0.42 + 0.26 * prop_contact));
	return clamp(kelp + prop_contact * 0.25, 0.0, 1.0);
}

ShoalRockSample shoal_rock_outcrop(vec3 p3, vec3 face, float rock, float flow, float strata) {
	vec3 tile = p3 / 1.32 + 0.10 * sin(p3.yzx * 0.68 + p3.zxy * 0.39);
	vec3 dx = dFdx(tile);
	vec3 dy = dFdy(tile);
	if (rock <= 0.005) { return ShoalRockSample(dark_outcrop_rock.rgb, 0.88, 0.0); }
	vec3 w = pow(abs(face), vec3(6.0));
	w /= max(dot(w, vec3(1.0)), 0.001);
	vec3 basalt = shoal_triplanar(littoral_basalt_paint, tile, w, dx, dy);
	float bedding = shoal_noise(vec2(dot(p3.xz, vec2(0.78, 0.62)) * 0.12, p3.y * 0.46 + flow * 0.55));
	float relief = 0.15 * bedding + 0.09 * strata + 0.05 * flow;
	vec3 albedo = mix(dark_outcrop_rock.rgb, pale_outcrop_rock.rgb, smoothstep(0.28, 0.72, bedding * 0.65 + strata * 0.35));
	albedo = albedo * (0.76 + basalt * 0.88) + min(basalt, vec3(0.20)) * 0.34;
	float rel_h = shoal_elevation - tide_level;
	float barnacles = smoothstep(-0.15, 0.18, rel_h) * (1.0 - smoothstep(0.55, 1.35, rel_h)) * smoothstep(0.32, 0.76, strata);
	if (barnacles > 0.008) {
		vec3 shell_rock = shoal_triplanar(littoral_shell_paint, tile * 1.35 + vec3(0.21), w, dx * 1.35, dy * 1.35);
		albedo = mix(albedo, shell_rock * 1.05, barnacles * 0.58);
	}
	float salt = smoothstep(0.85, 2.20, rel_h) * (1.0 - smoothstep(2.8, 5.2, rel_h)) * smoothstep(0.45, 0.82, flow);
	if (salt > 0.008) {
		vec3 salt_rock = shoal_triplanar(littoral_salt_paint, tile * 0.82, w, dx * 0.82, dy * 0.82);
		albedo = mix(albedo, salt_rock * 1.12, salt * 0.46);
	}
	float rock_wet = 1.0 - smoothstep(-0.10, 0.48, rel_h + (flow - 0.5) * 0.18);
	return ShoalRockSample(albedo * mix(1.0, 0.56, rock_wet), mix(0.88 - 0.08 * bedding, 0.18, rock_wet), relief);
}

void vertex() {
	shoal_local = VERTEX;
	shoal_world_normal = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	rain_face = shoal_world_normal;
	shoal_elevation = (MODEL_MATRIX * vec4(VERTEX, 1.0)).y;
}

void fragment() {
	vec2 p = shoal_local.xz;
	vec3 face = normalize(shoal_world_normal);
	float face_up = clamp(face.y, 0.0, 1.0);
	float pixel_m = max(fwidth(p.x), fwidth(p.y));
	// Vertex color contract: r=rock headland, g=upland dune/turf, b=runnel trough, a=wrack/shingle strandline.
	float rock = clamp(COLOR.r, 0.0, 1.0);
	float upland = clamp(COLOR.g, 0.0, 1.0);
	float runnel = clamp(COLOR.b, 0.0, 1.0);
	float strand = clamp(COLOR.a, 0.0, 1.0);

	float flow = shoal_noise(p * 0.17);
	float strata = shoal_noise(vec2(p.x * 0.24 + p.y * 0.16, p.y * 0.85));
	float gravel = shoal_noise(p * 2.35);
	float macro_drift = shoal_noise(p * 0.048 + vec2(flow * 1.4, strata * 1.1));
	float shell_band = smoothstep(0.46, 0.84, macro_drift * 0.62 + strata * 0.38);
	ShoalWetness wet = shoal_tidal_state(p, shoal_elevation, face_up, runnel, flow, gravel, rock);

	vec2 bend = sin(p.yx * vec2(0.21, 0.16) + 0.38 * sin(p * 0.33));
	vec2 sand_uv = BEACH_TURN * (p + 0.56 * bend + 0.16 * gravel) / 2.75;
	vec2 sand_dx = dFdx(sand_uv);
	vec2 sand_dy = dFdy(sand_uv);
	float shingle_mask = clamp(strand * 0.68 + runnel * 0.28 + smoothstep(0.60, 0.88, gravel) * 0.30, 0.0, 1.0);
	float silt_mask = clamp(max(wet.submerged, runnel * 0.55 * wet.swash_mirror), 0.0, 1.0);
	vec3 beach_paint = shoal_beach_pigment(sand_uv, sand_dx, sand_dy, shingle_mask, silt_mask);

	vec3 sand_base = north_sea_sand_palette(
			dry_shell_sand.rgb, damp_washed_sand.rgb, wet_swash_sand.rgb, submerged_silt.rgb,
			wet.swash_mirror, wet.damp, wet.submerged, macro_drift, shell_band);
	// Modulate pale North Sea shell sand with painterly brushstroke contrast without dragging albedo warm or dark.
	float raw_paint_luma = max(dot(beach_paint, NORTH_SEA_LUMA), 0.08);
	float paint_detail = clamp(raw_paint_luma / 0.23, 0.80, 1.24);
	vec3 paint_chroma = clamp(beach_paint / raw_paint_luma, vec3(0.80), vec3(1.20));
	vec3 sand_albedo = sand_base * mix(vec3(1.0), paint_chroma, 0.26) * mix(1.0, paint_detail, 0.58);
	sand_albedo *= 0.94 + 0.07 * flow + 0.05 * gravel;

	float upland_zone = upland * (1.0 - wet.damp * 0.85) * (1.0 - rock);
	ShoalTurfSample turf = shoal_dune_turf(p, upland_zone, macro_drift, flow, strata, gravel);
	sand_albedo = mix(sand_albedo, turf.albedo, turf.cover);
	float wrack_deposit = shoal_apply_strandline(p, sand_uv, sand_dx, sand_dy, strand * (1.0 - turf.cover * 0.82),
			macro_drift, flow, gravel, sand_albedo);

	mat3 mv_normal = mat3(VIEW_MATRIX) * MODEL_NORMAL_MATRIX;
	float ripple_weight = (1.0 - rock) * (1.0 - turf.cover * 0.86) * (1.0 - wet.swash_mirror * 0.82)
			* (1.0 - wrack_deposit * 0.45) * smoothstep(0.48, 0.86, face_up);
	float ripple_crest;
	vec3 sand_normal = north_sea_wind_ripple_normal(sand_ripple_normal, p, NORMAL, mv_normal, ripple_weight, ripple_crest);
	if (turf.cover > 0.005) {
		vec3 turf_grad = mv_normal * vec3(turf.slope.x, 0.0, turf.slope.y);
		turf_grad -= sand_normal * dot(turf_grad, sand_normal);
		sand_normal = normalize(sand_normal - turf_grad * DUNE_TURF_SLOPE_GAIN);
	}
	float sparkle = north_sea_shell_sparkle(p, sand_normal, VIEW, pixel_m) * (1.0 - rock) * (1.0 - turf.cover) * (1.0 - wet.submerged);
	sand_albedo *= 1.0 + ripple_crest * (0.064 + 0.015 * wet.submerged) + sparkle;

	ShoalRockSample outcrop = shoal_rock_outcrop(shoal_local, face, rock, flow, strata);
	float deep_depth = max(0.0, tide_level - shoal_elevation);
	float abyss_t = smoothstep(DEEP_SEABED_FADE_M.x, DEEP_SEABED_FADE_M.y, deep_depth);
	ALBEDO = mix(mix(sand_albedo, outcrop.albedo, rock), DEEP_ABYSS_SEABED, abyss_t * 0.88);
	float sand_rough = mix(0.88, 0.44, wet.damp) + 0.05 * gravel;
	sand_rough = mix(sand_rough, turf.roughness, turf.cover);
	sand_rough = mix(sand_rough, mix(0.10, 0.16, gravel * 0.60 + strata * 0.40), wet.swash_mirror);
	sand_rough = mix(sand_rough, 0.48, wrack_deposit * 0.68 * (1.0 - wet.swash_mirror));
	ROUGHNESS = mix(clamp(mix(sand_rough, outcrop.roughness, rock), 0.09, 0.96), 0.94, abyss_t);
	SPECULAR = mix(mix(mix(0.28, 0.72, wet.swash_mirror), 0.38, rock), 0.08, abyss_t);
	METALLIC = 0.0;
	NORMAL = shoal_fracture_normal(sand_normal, VERTEX, outcrop.relief * 1.45, rock * (1.0 - abyss_t));

	rain_finish(surface_moisture(rain_face) * (1.0 - wet.swash_mirror * 0.78), strata * 0.65, mix(0.32, 0.28, rock), ALBEDO, ROUGHNESS);
	float rain_pool = rain_surface_pool(rain_ground.y, clamp(runnel * 0.75 + (1.0 - gravel) * 0.35, 0.0, 1.0), face_up) * (1.0 - rock);
	ROUGHNESS = mix(ROUGHNESS, min(ROUGHNESS, 0.11), rain_pool);
	ALBEDO *= 1.0 - 0.14 * rain_pool;

	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	land_sun_visibility = surface_directional_transmission(world, solar_direction);
	land_specular = SPECULAR;
	painted_form_strength = 0.65 * mix(0.68, 1.0, smoothstep(0.08, 0.36, ROUGHNESS));
	vec4 sky_irrad = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world);
	float water_sheet = clamp(max(wet.swash_mirror, rain_pool), 0.0, 1.0) * (1.0 - wet.submerged) * (1.0 - rock);
	north_sea_swash_glaze(ALBEDO, ROUGHNESS, NORMAL, VIEW, sky_irrad, water_sheet, wet.recede_foam * (1.0 - wet.submerged));
	IRRADIANCE = terrain_skylight(UV2, sky_irrad);
}
