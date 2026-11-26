shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, ambient_light_disabled;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/weather/shallow_caustics.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_swash.gdshaderinc"
#include "res://world/weather/foam_transport_sampling.gdshaderinc"
#include "res://world/island/tracks/boot_relief.gdshaderinc"
#include "res://world/ecology/shore_sediment.gdshaderinc"

uniform vec4 shell_sand : source_color = vec4(0.70, 0.625, 0.515, 1.0);
uniform vec4 washed_sand : source_color = vec4(0.43, 0.40, 0.36, 1.0);
uniform vec4 drowned_silt : source_color = vec4(0.36, 0.40, 0.35, 1.0);
uniform vec4 basalt_scree : source_color = vec4(0.19, 0.23, 0.235, 1.0);
uniform vec3 shelf_sky_irradiance = vec3(0.0);
uniform float swash_activity = 0.0;
const float DAMP_SAND_REACH_M = 0.75;
const float SATURATED_SAND_DARKENING = 0.38;
const float CAPILLARY_OFFSET_M = 0.12;
varying vec3 site;
varying vec3 surveyed_bed;
varying vec3 view_grain_tilt;

float hash(vec2 p) {
	vec3 q = fract(vec3(p.xyx) * 0.1031);
	q += dot(q, q.yzx + 33.33);
	return fract((q.x + q.y) * q.z);
}

float field(vec2 p) {
	vec2 cell = floor(p);
	vec2 weight = smoothstep(vec2(0), vec2(1), fract(p));
	float lo = mix(hash(cell), hash(cell + vec2(1, 0)), weight.x);
	float hi = mix(hash(cell + vec2(0, 1)), hash(cell + vec2(1)), weight.x);
	return mix(lo, hi, weight.y);
}

void vertex() {
	site = VERTEX;
	view_grain_tilt = MODELVIEW_NORMAL_MATRIX * vec3(0.020, 0.0, 0.059);
	surveyed_bed = (coast_from_world * MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	caustic_parcel_depth = shelf_receiver(surveyed_bed,
			caustic_strength > 0.0 && solar_direction.y > 0.0, swash_activity > 0.0);
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

struct SandDetail {
	float sand;
	float dry;
	float strata;
	float gravel;
	float ridge;
	float mica;
};

vec3 sediment_pigment(float sand_mask, float pixel_m, out SandDetail detail) {
	vec2 p = site.xz;
	float flow = field(p * 0.20);
	float strata = field(vec2(p.x * 0.25 + p.y * 0.17, p.y * 0.91));
	float gravel = field(p * 2.5);
	float patch = smoothstep(0.32, 0.74, gravel * 0.17 + strata * 0.27 + flow * 0.56);
	float wet_edge = 0.60 + 0.23 * sin(p.x * 0.43) + 0.16 * (flow - 0.5);
	float dry = smoothstep(wet_edge - 0.4, wet_edge + 0.30, site.y);
	float underwater = 1.0 - smoothstep(-1.8, -0.01, site.y);
	float sand = max(sand_mask, underwater * (0.22 + 0.65 * patch));
	vec3 grains = mix(washed_sand.rgb, shell_sand.rgb, dry) * (0.82 + 0.18 * flow + 0.13 * gravel);
	grains = mix(grains, drowned_silt.rgb * (0.72 + 0.4 * strata), underwater);
	vec3 stone = basalt_scree.rgb * (0.65 + 0.72 * strata + 0.25 * gravel);
	float ripple_phase = dot(p, vec2(1.8, 14.1)) + 2.6 * sin(p.x * 0.6 + p.y * 0.24) + flow * 8.2;
	float ridge = cos(ripple_phase) * (1.0 - smoothstep(0.13, 1.6, fwidth(ripple_phase)));
	float tide_mark = 1.0 - smoothstep(0.02, 0.16, abs(site.y - 0.87 + (strata - 0.5) * 0.35));
	grains *= 1.0 - tide_mark * patch * 0.16;
	float mica = field(p * 63.0) - 0.5;
	float resolution = 1.0 - smoothstep(0.01, 0.04, pixel_m);
	detail = SandDetail(sand, dry, strata, gravel, ridge, mica);
	return mix(stone, grains * (1.0 + ridge * (0.022 + 0.025 * underwater) + mica * resolution * 0.20), sand);
}

float sand_afterwash(float sand, float column, float pixel_m, inout vec3 pigment) {
	if (swash_activity <= 0.0 || sand <= 0.01 || column <= -DAMP_SAND_REACH_M || column >= WATER_EDGE_DEPTH_M) return 0.0;
	float retained = retained_sand_at(surveyed_bed.xz);
	float damp = smoothstep(-DAMP_SAND_REACH_M, -AFTERWASH_EXPOSURE_M.x, column)
			* (1.0 - smoothstep(0.0, WATER_EDGE_DEPTH_M, column));
	pigment *= 1.0 - SATURATED_SAND_DARKENING * damp * retained * sand * swash_activity;
	if (pixel_m >= STRANDED_FAR_FADE_M.y || exposed_afterwash(column) <= 0.0) return 0.0;
	return sand * swash_activity * stranded_lace(surveyed_bed.xz, retained, column, pixel_m, backwash_direction(rain_face));
}

const vec3 DEBUG_BACKGROUND = vec3(0.018);

float cell_water_column(vec2 barrier, float level) {
	if (barrier.g <= 0.0) return 0.0;
	ivec2 cell = tide_pool_cell(surveyed_bed.xz, textureSize(u_TidalTerrain, 0));
	return level - texelFetch(u_TidalTerrain, cell, 0).r;
}

vec3 pool_debug_color(vec2 barrier, vec2 state, float bed_y) {
	if (u_TidePoolDebugMode == TIDE_DEBUG_CUTOUT)
		return barrier.g > 0.0 && u_WaveEnvelope <= barrier.r ? vec3(1.0, 0.0, 1.0) : DEBUG_BACKGROUND;
	if (u_TidePoolDebugMode == TIDE_DEBUG_PITS)
		return barrier.g > 0.0 ? vec3(0.0, 0.62, 1.0) : DEBUG_BACKGROUND;
	if (u_TidePoolDebugMode == TIDE_DEBUG_STATE) {
		float stored = cell_water_column(barrier, state.r);
		float column = barrier.g > 0.0 && stored > 0.001 ? clamp(state.r - bed_y, 0.0, 1.0) : 0.0;
		return vec3(column, state.g, 0.0);
	}
	// Centre the heat ramp on the intertidal zone while retaining contrast on the deeper shelf.
	float heat = 0.5 + atan(barrier.r) / PI;
	return mix(mix(vec3(0.025, 0.02, 0.32), vec3(0.0, 0.68, 0.74), min(2.0 * heat, 1.0)),
			vec3(1.0, 0.48, 0.03), max(2.0 * heat - 1.0, 0.0));
}

void sediment_footprint(vec3 view_position, vec3 world, SandDetail detail, float moisture, float pixel_m,
		inout vec3 pigment, inout float roughness, inout vec3 normal, out float ao) {
	vec3 mark = ground_print(world, true, detail.dry * (1.0 - moisture), detail.mica, pixel_m) * detail.sand;
	normal = relief_normal(view_position, normal, mark.x);
	ao = 1.0 - 0.32 * clamp(-mark.x / 0.015, 0.0, 1.0);
	pigment *= 1.0 - mark.y * mix(0.34, 0.22, detail.dry);
	roughness = mix(roughness, min(roughness, mix(0.24, 0.74, detail.dry)), clamp(mark.y, 0.0, 1.0));
}

vec3 sediment_light(vec3 world, mat4 inverse_view, float connected, vec3 normal, float ao, vec3 pigment,
		out float sun_visibility) {
	float sunlight = solar_cloud_transmission(world, solar_direction);
	vec2 focus = mix(vec2(1.0), shallow_light_gains(caustic_parcel_depth, mat3(coast_from_world) * solar_direction,
			sunlight * island_solar_gain), connected);
	sun_visibility = sunlight * focus.x;
	// The continuous shelf extends outside the cliff GI volume. Its sky fill must survive frustum culling of the cliffs.
	float sky_exposure = 0.5 + 0.5 * (mat3(inverse_view) * normal).y;
	return pigment * shelf_sky_irradiance * (sky_exposure * ao * focus.y);
}

void finish_wet_sand(float wet, float connected, float sand, float pixel_m, vec3 macro_normal,
		inout vec3 pigment, inout float roughness, inout vec3 normal) {
	pigment *= mix(1.0, 0.38, wet);
	roughness = mix(roughness, 0.08, wet);
	normal = normalize(mix(normal, macro_normal, wet * 0.6));
	float lace = sand_afterwash(sand * connected, caustic_parcel_depth.z, pixel_m, pigment);
	pigment = mix(pigment, STRANDED_LACE_PIGMENT, lace);
	roughness = mix(roughness, 0.72, lace);
}

void fragment() {
	float connected = tide_pool_ocean_alpha(surveyed_bed.xz, u_WaveEnvelope);
	float pixel_m = max(fwidth(site.x), fwidth(site.z));
	SandDetail detail;
	ALBEDO = sediment_pigment(COLOR.r, pixel_m, detail);
	vec2 capillary_m = vec2(detail.strata - 0.5, detail.gravel - 0.5) * CAPILLARY_OFFSET_M;
	float wet = tide_pool_sand_wetness(surveyed_bed.xz, capillary_m) * COLOR.r;
	vec3 macro_normal = NORMAL;
	NORMAL = normalize(NORMAL + view_grain_tilt * detail.ridge * detail.sand);
	ROUGHNESS = mix(0.40, 0.88, detail.dry) + 0.09 * detail.gravel;
	vec2 sill = tide_pool_barrier(surveyed_bed.xz);
	float pit = smoothstep(0.02, 0.26, sill.g) * (1.0 - smoothstep(mean_tide_m + tidal_amplitude_m, mean_tide_m + 2.0, sill.r));
	grade_sediment(surveyed_bed, rain_face, pit, detail.gravel, ALBEDO, ROUGHNESS);
	SPECULAR = mix(0.42, 0.25, detail.dry);
	float moisture = surface_moisture(rain_face);
	rain_finish(moisture * detail.dry, detail.strata * 0.65, 0.46, ALBEDO, ROUGHNESS);
	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	sediment_footprint(VERTEX, world, detail, moisture, pixel_m, ALBEDO, ROUGHNESS, NORMAL, AO);
	finish_wet_sand(wet, connected, COLOR.r, pixel_m, macro_normal, ALBEDO, ROUGHNESS, NORMAL);
	float sun_visibility;
	EMISSION = sediment_light(world, INV_VIEW_MATRIX, connected, NORMAL, AO, ALBEDO, sun_visibility);
	land_sun_visibility = sun_visibility;
	land_specular = SPECULAR;
	if (u_TidePoolDebugMode != TIDE_DEBUG_OFF && tide_pool_in_survey(surveyed_bed.xz)) {
		ALBEDO = vec3(0.0);
		EMISSION = pool_debug_color(tide_pool_barrier(surveyed_bed.xz), tide_pool_state(surveyed_bed.xz), surveyed_bed.y);
		land_specular = 0.0;
	}
}
