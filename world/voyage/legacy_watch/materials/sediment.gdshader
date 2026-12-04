shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, ambient_light_disabled;
#include "res://world/voyage/legacy_watch/ecology/datum.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/weather/coast_frame.gdshaderinc"
#include "res://world/ecology/shore_sediment.gdshaderinc"
#include "res://world/ecology/north_sea_sand.gdshaderinc"

uniform vec4 shell_sand : source_color = vec4(0.645, 0.635, 0.592, 1.0);
uniform vec4 washed_sand : source_color = vec4(0.410, 0.422, 0.416, 1.0);
uniform vec4 drowned_silt : source_color = vec4(0.305, 0.365, 0.355, 1.0);
uniform vec4 basalt_scree : source_color = vec4(0.19, 0.23, 0.235, 1.0);
uniform float u_TideLevel = 0.0;
uniform sampler2D sand_ripple_normal : hint_normal, repeat_enable, filter_linear_mipmap_anisotropic;
// The voyage coast uses its archived habitat maps without WATCH's tide-pool survey.
const float NO_TIDE_POOL_MUD = 0.0;
varying vec3 site;
varying vec3 surveyed_bed;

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
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

struct SandDetail {
	float sand;
	float dry;
	float swash_mirror;
	float recede_foam;
	float strata;
	float gravel;
	float underwater;
};

vec3 sediment_pigment(float sand_mask, out SandDetail detail) {
	vec2 p = site.xz;
	float flow = field(p * 0.20);
	float strata = field(vec2(p.x * 0.25 + p.y * 0.17, p.y * 0.91));
	float gravel = field(p * 2.5);
	float macro_drift = field(p * 0.052 + vec2(flow * 1.2, strata * 0.9));
	float patch = smoothstep(0.32, 0.74, gravel * 0.17 + strata * 0.27 + flow * 0.56);
	float rel_h = site.y - u_TideLevel;
	float jitter = 0.16 * sin(p.x * 0.43 + p.y * 0.27) + 0.14 * (flow - 0.5);
	float underwater = 1.0 - smoothstep(-1.5, -0.02, rel_h);
	float swash_mirror = (1.0 - smoothstep(-0.04, 0.28, rel_h + jitter * 0.72)) * smoothstep(0.46, 0.86, rain_face.y);
	float damp = clamp(max(1.0 - smoothstep(0.24, 0.92, rel_h + jitter), swash_mirror), 0.0, 1.0);
	float dry = 1.0 - damp;
	float sand = max(sand_mask, underwater * (0.22 + 0.65 * patch));
	float shell_band = smoothstep(0.44, 0.84, macro_drift * 0.58 + strata * 0.42) * dry;
	vec3 wet_col = washed_sand.rgb * vec3(0.76, 0.81, 0.84);
	vec3 grains = north_sea_sand_palette(
			shell_sand.rgb, washed_sand.rgb, wet_col, drowned_silt.rgb,
			swash_mirror, damp, underwater, macro_drift, shell_band);
	grains *= 0.91 + 0.10 * flow + 0.08 * gravel;
	vec3 stone = basalt_scree.rgb * (0.65 + 0.72 * strata + 0.25 * gravel);
	float tide_mark = 1.0 - smoothstep(0.02, 0.16, abs(rel_h - 0.87 + (strata - 0.5) * 0.35));
	grains *= 1.0 - tide_mark * patch * 0.14;
	float recede_foam = north_sea_recede_foam(p, rel_h, jitter, flow, gravel, rain_face.y) * sand;
	detail = SandDetail(sand, dry, swash_mirror, recede_foam, strata, gravel, underwater);
	return mix(stone, grains, sand);
}

void fragment() {
	float pixel_m = max(fwidth(site.x), fwidth(site.z));
	SandDetail detail;
	ALBEDO = sediment_pigment(COLOR.r, detail);
	float ripple_weight = detail.sand * (1.0 - detail.swash_mirror * 0.80) * smoothstep(0.46, 0.86, rain_face.y);
	float ripple_crest;
	NORMAL = north_sea_wind_ripple_normal(
			sand_ripple_normal, site.xz, NORMAL, mat3(VIEW_MATRIX) * MODEL_NORMAL_MATRIX, ripple_weight, ripple_crest);
	float sparkle = north_sea_shell_sparkle(site.xz, NORMAL, VIEW, pixel_m) * detail.sand * (1.0 - detail.underwater);
	ALBEDO *= 1.0 + ripple_crest * (0.082 + 0.022 * detail.underwater) + sparkle;
	ROUGHNESS = mix(0.42, 0.88, detail.dry) + 0.08 * detail.gravel;
	vec3 north_sea_base = ALBEDO;
	grade_sediment(surveyed_bed, rain_face, NO_TIDE_POOL_MUD, detail.gravel, ALBEDO, ROUGHNESS);
	ALBEDO = north_sea_regrade_pigment(ALBEDO, north_sea_base, detail.sand);
	SPECULAR = mix(mix(0.46, 0.26, detail.dry), 0.70, detail.swash_mirror * detail.sand);
	float moisture = surface_moisture(rain_face);
	rain_finish(moisture * detail.dry, detail.strata * 0.65, 0.44, ALBEDO, ROUGHNESS);
	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float water_film = detail.swash_mirror * detail.sand * (1.0 - detail.underwater);
	vec4 glaze_sky = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world);
	north_sea_swash_glaze(ALBEDO, ROUGHNESS, NORMAL, VIEW, glaze_sky, water_film, detail.recede_foam * (1.0 - detail.underwater));
	land_sun_visibility = surface_directional_transmission(world, solar_direction);
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world, 0.0);
	land_specular = SPECULAR;
}
