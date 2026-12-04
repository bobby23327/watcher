shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, ambient_light_disabled;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/weather/shallow_caustics.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_swash.gdshaderinc"
#include "res://world/weather/foam_transport_sampling.gdshaderinc"
#include "res://world/island/tracks/boot_relief.gdshaderinc"
#include "res://world/ecology/shore_sediment.gdshaderinc"
#include "res://world/ecology/north_sea_sand.gdshaderinc"

uniform vec4 shell_sand : source_color = vec4(0.645, 0.635, 0.592, 1.0);
uniform vec4 washed_sand : source_color = vec4(0.410, 0.422, 0.416, 1.0);
uniform vec4 drowned_silt : source_color = vec4(0.305, 0.365, 0.355, 1.0);
uniform vec4 basalt_scree : source_color = vec4(0.19, 0.23, 0.235, 1.0);
uniform vec3 shelf_sky_irradiance = vec3(0.0);
uniform float swash_activity = 0.0;
uniform sampler2D runup_foam_density : repeat_enable, filter_linear_mipmap;
uniform sampler2D sand_ripple_normal : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
const float DAMP_SAND_REACH_M = 0.75;
const float SATURATED_SAND_DARKENING = 0.38;
const float CAPILLARY_OFFSET_M = 0.12;
const vec2 RUNUP_FILM_HEIGHT_M = vec2(0.055, 0.28);
const float BORE_FEED_DISTANCE_M = 1.8;
const float MAX_BORE_HEAD_M = 0.48;
const float INCIDENT_PACKET_HEAD_GAIN = 0.87;
const float LOCAL_WATER_RISE_GAIN = 0.24;
const vec2 RUNUP_ONSET_HEAD_M = vec2(0.015, 0.15);
const vec2 RUNUP_FILM_EDGE_M = vec2(-0.015, 0.045);
const vec2 RUNUP_FOAM_RIM_M = vec2(0.025, 0.15);
const float RUNUP_OVERLAP_M = 0.30;
const vec3 RUNUP_FOAM_PIGMENT = vec3(0.82, 0.90, 0.92);
const vec3 RUNUP_WATER_PIGMENT = vec3(0.064, 0.17, 0.18);
varying vec3 site;
varying vec3 surveyed_bed;
varying float bore_head_m;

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
	surveyed_bed = (coast_from_world * MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	caustic_parcel_depth = shelf_receiver(surveyed_bed,
			caustic_strength > 0.0 && solar_direction.y > 0.0, swash_activity > 0.0);
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	bore_head_m = 0.0;
	if (swash_activity > 0.0 && COLOR.r > 0.0 && abs(caustic_parcel_depth.z) < DAMP_SAND_REACH_M + MAX_BORE_HEAD_M) {
		vec2 feeder = surveyed_bed.xz + BORE_FEED_DISTANCE_M * backwash_direction(rain_face);
		float packet = particle_wave_surface(feeder, wave_clock).x;
		float rise = surveyed_bed.y + caustic_parcel_depth.z - (u_TideLevel + offshore_height(surveyed_bed.xz));
		bore_head_m = clamp(INCIDENT_PACKET_HEAD_GAIN * packet + LOCAL_WATER_RISE_GAIN * rise, 0.0, MAX_BORE_HEAD_M);
	}
}

struct SandDetail {
	float sand;
	float dry;
	float strata;
	float gravel;
	float underwater;
	float mica;
};

vec3 sediment_pigment(float sand_mask, out SandDetail detail) {
	vec2 p = site.xz;
	float flow = field(p * 0.20);
	float strata = field(vec2(p.x * 0.25 + p.y * 0.17, p.y * 0.91));
	float gravel = field(p * 2.5);
	float macro_drift = field(p * 0.052 + vec2(flow * 1.2, strata * 0.9));
	float patch = smoothstep(0.32, 0.74, gravel * 0.17 + strata * 0.27 + flow * 0.56);
	float wet_edge = 0.60 + 0.23 * sin(p.x * 0.43) + 0.16 * (flow - 0.5);
	float dry = smoothstep(wet_edge - 0.4, wet_edge + 0.30, site.y);
	float underwater = 1.0 - smoothstep(-1.8, -0.01, site.y);
	float sand = max(sand_mask, underwater * (0.22 + 0.65 * patch));
	float shell_band = smoothstep(0.44, 0.84, macro_drift * 0.58 + strata * 0.42) * dry;
	vec3 wet_col = washed_sand.rgb * vec3(0.76, 0.81, 0.84);
	vec3 grains = north_sea_sand_palette(
			shell_sand.rgb, washed_sand.rgb, wet_col, drowned_silt.rgb,
			0.0, 1.0 - dry, underwater, macro_drift, shell_band);
	grains *= 0.91 + 0.10 * flow + 0.08 * gravel;
	vec3 stone = basalt_scree.rgb * (0.65 + 0.72 * strata + 0.25 * gravel);
	float tide_mark = 1.0 - smoothstep(0.02, 0.16, abs(site.y - 0.87 + (strata - 0.5) * 0.35));
	grains *= 1.0 - tide_mark * patch * 0.14;
	float mica = north_sea_fine_grain(p);
	detail = SandDetail(sand, dry, strata, gravel, underwater, mica);
	return mix(stone, grains, sand);
}

vec2 sand_afterwash(float sand, float column, float pixel_m, inout vec3 pigment) {
	if (swash_activity <= 0.0 || sand <= 0.01 || column >= WATER_EDGE_DEPTH_M) return vec2(0.0);
	float retained = retained_sand_at(surveyed_bed.xz);
	if (retained <= 0.008) return vec2(0.0);
	float exposed = sand * swash_activity * (1.0 - smoothstep(0.0, WATER_EDGE_DEPTH_M, column));
	pigment *= 1.0 - SATURATED_SAND_DARKENING * exposed * retained;
	float sheet = exposed * draining_sand_water(surveyed_bed.xz, retained, pixel_m);
	float lace = 0.0;
	if (pixel_m < STRANDED_FAR_FADE_M.y)
		lace = sand * swash_activity * stranded_lace(surveyed_bed.xz, retained, column, pixel_m, backwash_direction(rain_face));
	return vec2(sheet, lace);
}

vec2 event_runup(float sand, float pixel_m) {
	CoastContact hit = coast_impact(surveyed_bed.xz, wave_clock);
	float phase = hit.age / SWASH_DURATION_S;
	if (hit.energy <= 0.0 || hit.kind != COAST_BEACH || phase < 0.0 || phase >= 1.0) return vec2(0.0);
	float lift = mix(RUNUP_FILM_HEIGHT_M.x, RUNUP_FILM_HEIGHT_M.y, hit.energy);
	float below_head = 1.0 - smoothstep(0.0, lift, surveyed_bed.y - (u_TideLevel + hit.height));
	float fleck = swash_noise(surveyed_bed.xz, wave_clock, pixel_m);
	float inland = -dot(hit.offset, hit.outward);
	float across = abs(dot(hit.offset, vec2(-hit.outward.y, hit.outward.x)));
	float front = beach_runup_m(hit, phase) + fleck * 0.28 - 0.12 * across * across;
	float sheet = smoothstep(-0.22, 0.04, front - inland) * smoothstep(-0.9, -0.18, inland);
	float fade = smoothstep(0.0, 0.09, phase) * (1.0 - smoothstep(0.71, 1.0, phase));
	float supply = sand * swash_activity * below_head * fade * (1.0 - smoothstep(1.1, 2.35, across));
	float film = supply * sheet * smoothstep(0.02, 0.38, hit.energy);
	float rim = 1.0 - smoothstep(0.04, 0.39, abs(front - inland));
	float bubbles = smoothstep(-0.27, 0.18, fleck);
	return vec2(film, film * mix(0.17 * bubbles, 0.48 + 0.51 * bubbles, rim));
}

vec2 active_beach_wash(float sand, float column, float pixel_m) {
	if (sand <= 0.01 || swash_activity <= 0.0 || column >= RUNUP_OVERLAP_M) return vec2(0.0);
	vec2 strike = event_runup(sand, pixel_m);
	float energy = smoothstep(RUNUP_ONSET_HEAD_M.x, RUNUP_ONSET_HEAD_M.y, bore_head_m);
	if (energy <= 0.0) return strike;
	// The kinetic head follows the incident packet. Its intersection with the sloping sand moves inland, then seaward.
	float fleck = swash_noise(surveyed_bed.xz, wave_clock, pixel_m);
	float thickness = column + bore_head_m * (1.0 + 0.27 * fleck);
	float film = sand * swash_activity * energy * smoothstep(RUNUP_FILM_EDGE_M.x, RUNUP_FILM_EDGE_M.y, thickness);
	film *= 1.0 - smoothstep(WATER_EDGE_DEPTH_M, RUNUP_OVERLAP_M, column);
	float rim = 1.0 - smoothstep(RUNUP_FOAM_RIM_M.x, RUNUP_FOAM_RIM_M.y, thickness);
	vec2 seaward = backwash_direction(rain_face);
	vec2 uv = (surveyed_bed.xz - seaward * bore_head_m) * 0.58 + vec2(0.11 * fleck);
	uv = 1.0 - abs(2.0 * fract(0.5 * uv) - 1.0);
	float bubbles = smoothstep(0.22, 0.78, texture(runup_foam_density, uv).r + 0.23 * fleck);
	return max(strike, vec2(film, film * mix(0.04 + 0.38 * bubbles, 0.22 + 0.77 * bubbles, rim)));
}

const vec3 DEBUG_BACKGROUND = vec3(0.018);

float cell_water_column(vec2 barrier, float level) {
	if (barrier.g <= 0.0) return 0.0;
	ivec2 cell = tide_pool_cell(surveyed_bed.xz, textureSize(u_TidalTerrain, 0));
	return level - texelFetch(u_TidalTerrain, cell, 0).r;
}

float exposed_sand_wetness(float wetness, vec2 barrier) {
	if (barrier.g <= 0.0 || wetness <= 0.0) return wetness;
	ivec2 size = textureSize(u_BarrierMap, 0);
	ivec2 cell = tide_pool_cell(surveyed_bed.xz, size);
	float level = texelFetch(u_PoolStateMap, cell, 0).r;
	float stored = level - texelFetch(u_TidalTerrain, cell, 0).r;
	float depth = level - surveyed_bed.y;
	if (stored <= RETAINED_FILM_DEPTH_M.x || depth <= 0.0) return wetness;
	vec2 cell_m = u_CoastBounds.zw / vec2(size);
	vec2 center = u_CoastBounds.xy + (vec2(cell) + 0.5) * cell_m;
	float film = smoothstep(RETAINED_FILM_DEPTH_M.x, RETAINED_FILM_DEPTH_M.y, stored);
	float bank = tide_pool_bank_support((surveyed_bed.xz - center) / cell_m, center, cell_m);
	float cover = tide_pool_bed_cover(bank, fwidth(bank), depth);
	// The overlying water already supplies transmission and a reflective interface over the sand.
	return wetness * (1.0 - film * cover);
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
	float sunlight = surface_directional_transmission(world, solar_direction);
	vec2 focus = mix(vec2(1.0), shallow_light_gains(caustic_parcel_depth, mat3(coast_from_world) * solar_direction,
			sunlight * island_solar_gain), connected);
	sun_visibility = sunlight * focus.x;
	// The continuous shelf extends outside the cliff GI volume. Its sky fill must survive frustum culling of the cliffs.
	float sky_exposure = 0.5 + 0.5 * (mat3(inverse_view) * normal).y;
	return pigment * shelf_sky_irradiance * (sky_exposure * ao * focus.y);
}

float finish_wet_sand(float wet, float connected, float sand, float pixel_m, vec3 macro_normal,
		inout vec3 pigment, inout float roughness, inout vec3 normal) {
	pigment *= mix(vec3(1.0), vec3(0.38, 0.41, 0.43), wet);
	roughness = mix(roughness, 0.10, wet);
	normal = normalize(mix(normal, macro_normal, wet * 0.65));
	float column = caustic_parcel_depth.z;
	vec2 wash = active_beach_wash(sand * connected, column, pixel_m);
	vec2 afterwash = sand_afterwash(sand * connected, column, pixel_m, pigment);
	wash.x = max(wash.x, afterwash.x);
	pigment = mix(pigment, RUNUP_WATER_PIGMENT, 0.48 * wash.x);
	roughness = mix(roughness, 0.13, wash.x);
	pigment = mix(pigment, STRANDED_LACE_PIGMENT, afterwash.y);
	roughness = mix(roughness, 0.72, afterwash.y);
	pigment = mix(pigment, RUNUP_FOAM_PIGMENT, wash.y);
	roughness = mix(roughness, 0.76, wash.y);
	return wash.x * (1.0 - wash.y);
}

void fragment() {
	float connected = tide_pool_ocean_alpha(surveyed_bed.xz, u_WaveEnvelope);
	float pixel_m = max(fwidth(site.x), fwidth(site.z));
	SandDetail detail;
	ALBEDO = sediment_pigment(COLOR.r, detail);
	vec2 capillary_m = vec2(detail.strata - 0.5, detail.gravel - 0.5) * CAPILLARY_OFFSET_M;
	vec2 sill = tide_pool_barrier(surveyed_bed.xz);
	float wet = exposed_sand_wetness(tide_pool_sand_wetness(surveyed_bed.xz, capillary_m) * COLOR.r, sill);
	vec3 macro_normal = NORMAL;
	float ripple_weight = detail.sand * (1.0 - wet * 0.56) * smoothstep(0.46, 0.86, rain_face.y);
	float ripple_crest;
	NORMAL = north_sea_wind_ripple_normal(
			sand_ripple_normal, site.xz, macro_normal, mat3(VIEW_MATRIX) * MODEL_NORMAL_MATRIX, ripple_weight, ripple_crest);
	float sparkle = north_sea_shell_sparkle(site.xz, NORMAL, VIEW, pixel_m) * detail.sand * (1.0 - detail.underwater);
	ALBEDO *= 1.0 + ripple_crest * (0.088 + 0.024 * detail.underwater) + sparkle;
	ROUGHNESS = mix(0.42, 0.88, detail.dry) + 0.08 * detail.gravel;
	float pit = smoothstep(0.02, 0.26, sill.g) * (1.0 - smoothstep(mean_tide_m + tidal_amplitude_m, mean_tide_m + 2.0, sill.r));
	vec3 north_sea_base = ALBEDO;
	grade_sediment(surveyed_bed, rain_face, pit, detail.gravel, ALBEDO, ROUGHNESS);
	ALBEDO = north_sea_regrade_pigment(ALBEDO, north_sea_base, detail.sand);
	SPECULAR = mix(0.46, 0.26, detail.dry);
	float moisture = surface_moisture(rain_face);
	rain_finish(moisture * detail.dry, detail.strata * 0.65, 0.44, ALBEDO, ROUGHNESS);
	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	sediment_footprint(VERTEX, world, detail, moisture, pixel_m, ALBEDO, ROUGHNESS, NORMAL, AO);
	float runup = finish_wet_sand(wet, connected, COLOR.r, pixel_m, macro_normal, ALBEDO, ROUGHNESS, NORMAL);
	vec4 sky_irrad = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world);
	float exposed_film = clamp(wet, 0.0, 1.0) * (1.0 - detail.underwater);
	float sun_visibility;
	// Compute diffuse shelf sky fill before grazing mirror reflection so sky irradiance is never squared through ALBEDO.
	EMISSION = sediment_light(world, INV_VIEW_MATRIX, connected, NORMAL, AO, ALBEDO, sun_visibility);
	north_sea_swash_glaze(ALBEDO, ROUGHNESS, NORMAL, VIEW, sky_irrad, exposed_film, 0.0);
	SPECULAR = mix(SPECULAR, 0.68, exposed_film);
	float grazing = pow(1.0 - clamp(dot(macro_normal, VIEW), 0.0, 1.0), 4.2);
	EMISSION += shelf_sky_irradiance * max(runup, exposed_film * 0.34) * mix(0.02, 0.72, grazing);
	if (cloud_wall_front.w > 0.0) { EMISSION *= wall_sky_transmission(world.xz * 0.001) / cloud_wall_light_carriers.z; }
	land_sun_visibility = sun_visibility;
	land_specular = SPECULAR;
	IRRADIANCE = sky_irrad;
	if (u_TidePoolDebugMode != TIDE_DEBUG_OFF && tide_pool_in_survey(surveyed_bed.xz)) {
		ALBEDO = vec3(0.0);
		EMISSION = pool_debug_color(tide_pool_barrier(surveyed_bed.xz), tide_pool_state(surveyed_bed.xz), surveyed_bed.y);
		land_specular = 0.0;
	}
}
