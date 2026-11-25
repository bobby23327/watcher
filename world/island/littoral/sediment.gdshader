shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx, ambient_light_disabled;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/weather/shallow_caustics.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_swash.gdshaderinc"
#include "res://world/weather/foam_transport_sampling.gdshaderinc"
#include "res://world/island/tracks/boot_relief.gdshaderinc"

uniform vec4 shell_sand : source_color = vec4(0.70, 0.625, 0.515, 1.0);
uniform vec4 washed_sand : source_color = vec4(0.43, 0.40, 0.36, 1.0);
uniform vec4 drowned_silt : source_color = vec4(0.36, 0.40, 0.35, 1.0);
uniform vec4 basalt_scree : source_color = vec4(0.19, 0.23, 0.235, 1.0);
uniform vec3 shelf_sky_irradiance = vec3(0.0);
uniform float swash_activity = 0.0;
varying vec3 site;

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
	caustic_parcel_depth = shelf_receiver((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz,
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

float sand_afterwash(float sand, float column, float pixel_m) {
	if (swash_activity <= 0.0 || sand <= 0.01 || pixel_m > 0.32 || exposed_afterwash(column) <= 0.0) return 0.0;
	vec2 downhill = length(rain_face.xz) > 0.01 ? normalize(rain_face.xz) : shore_wave_heading;
	return sand * swash_activity * stranded_lace(site.xz, retained_sand_at(site.xz), column, pixel_m, downhill);
}

void fragment() {
	float pixel_m = max(fwidth(site.x), fwidth(site.z));
	SandDetail detail;
	ALBEDO = sediment_pigment(COLOR.r, pixel_m, detail);
	vec3 tilt = (VIEW_MATRIX * vec4(0.020, 0.0, 0.059, 0.0)).xyz;
	NORMAL = normalize(NORMAL + tilt * detail.ridge * detail.sand);
	ROUGHNESS = mix(0.40, 0.88, detail.dry) + 0.09 * detail.gravel;
	SPECULAR = mix(0.42, 0.25, detail.dry);
	float moisture = surface_moisture(rain_face);
	rain_finish(moisture * detail.dry, detail.strata * 0.65, 0.46, ALBEDO, ROUGHNESS);
	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 print_relief = ground_print(world, true, detail.dry * (1.0 - moisture), detail.mica, pixel_m) * detail.sand;
	NORMAL = relief_normal(VERTEX, NORMAL, print_relief.x);
	float cavity = clamp(-print_relief.x / 0.015, 0.0, 1.0);
	AO = 1.0 - 0.32 * cavity;
	ALBEDO *= 1.0 - print_relief.y * mix(0.34, 0.22, detail.dry);
	ROUGHNESS = mix(ROUGHNESS, min(ROUGHNESS, mix(0.24, 0.74, detail.dry)), clamp(print_relief.y, 0.0, 1.0));
	float lace = sand_afterwash(COLOR.r, caustic_parcel_depth.z, pixel_m);
	ALBEDO = mix(ALBEDO, STRANDED_LACE_PIGMENT, lace);
	ROUGHNESS = mix(ROUGHNESS, 0.72, lace);
	float sunlight = solar_cloud_transmission(world, solar_direction);
	vec2 focus = shallow_light_gains(caustic_parcel_depth, solar_direction, sunlight * island_solar_gain);
	land_sun_visibility = sunlight * focus.x;
	land_specular = SPECULAR;
	// The continuous shelf extends outside the cliff GI volume. Its sky fill must survive frustum culling of the cliffs.
	float sky_exposure = 0.5 + 0.5 * (mat3(INV_VIEW_MATRIX) * NORMAL).y;
	EMISSION = ALBEDO * shelf_sky_irradiance * (sky_exposure * AO * focus.y);
}
