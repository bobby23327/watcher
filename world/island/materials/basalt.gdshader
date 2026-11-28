shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#define LAND_CLEARCOAT
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"
#include "res://world/island/materials/coastal_brush.gdshaderinc"
#include "res://world/island/materials/stone_reflection.gdshaderinc"
#include "res://world/weather/shore_impact/coast_wet_surface.gdshaderinc"
#include "res://world/island/materials/foam_reflection.gdshaderinc"
instance uniform float moss_strength : hint_range(0.0, 1.0) = 1.0;
#define BASALT_MOSS_STRENGTH moss_strength
#define BASALT_BRUSH_VARIATION
#include "res://world/ecology/coastal_rock.gdshaderinc"

instance uniform float anomaly : hint_range(0.0, 1.0) = 0.0;
varying vec3 point;
varying vec3 face;
varying float basalt_water_y;
const vec2 BASALT_STORM_REACH_M = vec2(5.1, 6.0);
const vec2 SATURATED_ALBEDO_FACTOR = vec2(0.35, 0.50);
const vec2 SATURATED_ROUGHNESS = vec2(0.055, 0.135);
const float RIVULETS_PER_M = 6.3;
const float RUNOFF_SPEED_MPS = 0.63;

float grain(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float field(vec3 p) {
	vec3 b = floor(p);
	vec3 t = fract(p);
	t = t * t * (3.0 - 2.0 * t);
	vec2 u = vec2(0.0, 1.0);
	float low = mix(mix(grain(b), grain(b + u.yxx), t.x), mix(grain(b + u.xyx), grain(b + u.yyx), t.x), t.y);
	float high = mix(mix(grain(b + u.xxy), grain(b + u.yxy), t.x), mix(grain(b + u.xyy), grain(b + u.yyy), t.x), t.y);
	return mix(low, high, t.z);
}

void vertex() {
	vec4 world = MODEL_MATRIX * vec4(VERTEX, 1.0);
	paint_position = world.xyz / BRUSH_TILE_METRES;
	wet_coast_point = (wet_coast_from_world * world).xyz;
	basalt_water_y = u_TideLevel;
	if (rock_chart.z > 0.0 && coastal_wet_enabled) {
		vec4 clip = PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(VERTEX, 1.0));
		// Include neighbouring columns so clipped triangles interpolate the same moving wetline at the viewport edge.
		const float CLIP_GUARD_M = 4.0;
		if (all(lessThan(abs(clip.xy), vec2(clip.w + CLIP_GUARD_M))))
			basalt_water_y = reflected_water_height(wet_coast_point.xz);
	}
	paint_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	point = VERTEX;
	face = NORMAL;
}

vec3 basalt_pigment(float dry, float wetness, float body, float wash) {
	vec3 wet = vec3(0.006,0.012,0.017);
	vec3 stone = vec3(0.062,0.089,0.107);
	return mix(wet,stone,dry*(1.0-wetness)) * (0.65+body*0.47+wash*0.19);
}

vec3 mineral_coat(vec3 stone, float body, float wash, float dry, float top, float salt, float ridge) {
	float lichen = smoothstep(0.54, 0.79, body * 0.55 + wash * 0.45) * dry * top;
	stone = mix(stone, vec3(0.167, 0.170, 0.101), lichen * 0.72);
	vec3 weathered_mineral = stone * 1.12 + vec3(0.025, 0.023, 0.018);
	return mix(stone, weathered_mineral, salt * ridge * 0.60);
}

float basalt_seams(vec3 p, float body, float brush_height) {
	float drift = 0.52 * (brush_height - p.y);
	float phase = p.y * 0.94 + drift + body * 1.05 + p.x * 0.055 + p.z * 0.037;
	float width = fwidth(phase);
	float strata = abs(fract(phase) - 0.5);
	float joints = (1.0 - smoothstep(0.02, 0.086 + width, strata)) * (1.0 - smoothstep(0.20, 0.50, width));
	return joints * mix(0.32, 1.0, smoothstep(0.24, 0.73, body));
}

struct StoneFace {
	vec3 rock;
	float damp;
	float dry;
	float tide;
	float salt;
	float wash;
	float seams;
};

StoneFace coastal_minerals(PaintSample paint, float tint, float brush_height) {
	float body = field(point * vec3(0.46, 0.39, 0.46));
	float wash = field(point * vec3(1.68, 0.19, 1.68));
	float seams = basalt_seams(point, body, brush_height);
	float dry = smoothstep(6.5, 17.8, point.y + (body - 0.5) * 7.0 + (wash - 0.5) * 3.0);
	float tide = smoothstep(3.0, 9.5, point.y + (wash - 0.5) * 3.8);
	float crystals = field(point * 8.4);
	float salt = smoothstep(0.66, 0.79, wash * 0.54 + crystals * 0.46) * dry;
	float wetness = smoothstep(0.37,0.57,wash + (0.48-paint.ridge)*0.53 - dry*0.16);
	float up = smoothstep(0.63, 0.91, face.y);
	vec3 rock = basalt_pigment(dry, wetness, body, wash);
	rock *= (0.80 + tint * 0.28) * (0.83 + crystals * 0.29) * (1.0 - 0.20 * seams * (1.0 - up));
	rock = mineral_coat(rock * (0.69 + 0.31 * tide), body, wash, dry, up, salt, paint.ridge);
	return StoneFace(rock, wetness, dry, tide, salt, wash, seams);
}

vec3 runoff_normal(vec3 normal, mat4 view, float flow, float relief, float pixel_width_m) {
	if (flow <= 0.001) return normal;
	vec3 gravity = normalize(mat3(wet_coast_from_world) * vec3(0.0, -1.0, 0.0));
	vec3 stone_normal = normalize(mat3(wet_coast_from_world) * rain_face);
	vec3 across = cross(gravity, stone_normal);
	float pitch = length(across);
	float resolved = 1.0 - smoothstep(0.20, 0.5, pixel_width_m * RIVULETS_PER_M);
	if (flow * pitch * resolved <= 0.001) return normal;
	across /= pitch;
	vec3 downhill = cross(stone_normal, across);
	float stream = dot(wet_coast_point, across) * RIVULETS_PER_M + relief * 0.7;
	float drain = dot(wet_coast_point, downhill) - RUNOFF_SPEED_MPS * coastal_wet_clock;
	float bead = sin(TAU * (0.92 * drain + 0.38 * stream));
	float ribs = sin(TAU * stream + 0.55 * bead);
	vec3 slope = across * (0.065 * ribs) + downhill * (0.025 * bead);
	return normalize(normal - mat3(view) * (inverse(mat3(wet_coast_from_world)) * slope) * (flow * pitch * resolved));
}

void basalt_seawater_finish(PaintSample paint, StoneFace stone, vec2 wet, vec3 normal, inout vec3 pigment, inout float roughness, inout vec3 detail_normal, mat3 view) {
	float wet_roughness = mix(0.08, 0.24, stone.tide) + 0.06 * paint.ridge;
	float damp = stone.damp * (1.0 - stone.salt);
	roughness = mix(mix(0.59, 0.85, max(stone.salt, paint.ridge)), wet_roughness, damp);
	living_rock(wet_coast_point, normal, stone.seams, rain_ground.y, false, pigment, roughness, detail_normal, view);
	rain_finish(surface_moisture(normal) * (1.0 - wet.x), clamp(0.62 * stone.wash + 0.38 * stone.seams, 0.0, 1.0), 0.40, pigment, roughness);
	pigment *= mix(1.0, mix(SATURATED_ALBEDO_FACTOR.x, SATURATED_ALBEDO_FACTOR.y, paint.ridge), wet.x);
	roughness = mix(roughness, mix(SATURATED_ROUGHNESS.x, SATURATED_ROUGHNESS.y, paint.ridge), wet.x);
}

void paint_basalt(PaintSample fine, vec3 brush, vec3 rock, float moisture, mat4 view, inout vec3 normal, out vec3 albedo) {
	const float BASALT_BRUSH_TILE_M = 13.6;
	PaintSample coat = sample_oil_paint(brush / BASALT_BRUSH_TILE_M + vec3(0.31, 0.57, 0.12));
	albedo = laid_pigment(broken_color(rock, fine.pigment), coat, mix(0.94, 0.62, moisture));
	normal = bristle_normal(normal, view, fine, mix(1.15, 0.29, moisture));
	normal = bristle_normal(normal, view, coat, mix(0.52, 0.18, moisture));
}

void fragment() {
	vec3 brush = coastal_brush_point(wet_coast_point);
	PaintSample paint = sample_oil_paint(brush / BRUSH_TILE_METRES);
	StoneFace stone = coastal_minerals(paint, COLOR.r, point.y + brush.y - wet_coast_point.y);
	vec2 strike = coast_wet_film(wet_coast_point, mix(BASALT_STORM_REACH_M.x, BASALT_STORM_REACH_M.y, stone.wash));
	vec4 lap = basalt_lap_film(stone.wash, basalt_water_y);
	vec2 wet = max(strike, lap.xy);
	float film = (0.4 + 0.6 * sin(stone.wash * 10.0 + dot(NORMAL, VIEW) * 4.0)) * anomaly;
	float damp = stone.damp * (1.0 - stone.salt);
	paint_basalt(paint, brush, stone.rock, max(damp, wet.x), VIEW_MATRIX, NORMAL, ALBEDO);
	NORMAL = runoff_normal(NORMAL, VIEW_MATRIX, max(strike.y, smoothstep(0.38, 0.94, surface_moisture(rain_face))), stone.wash, length(fwidth(wet_coast_point)));
	ALBEDO *= mix(vec3(0.89, 0.94, 0.99), vec3(1.10, 1.04, 0.93), coastal_patina(wet_coast_point));
	ALBEDO += film * vec3(0.029, 0.006, 0.076);
	METALLIC = 0.03 + anomaly*0.17;
	basalt_seawater_finish(paint, stone, wet, rain_face, ALBEDO, ROUGHNESS, NORMAL, mat3(VIEW_MATRIX));
	SPECULAR = mix(0.36,0.57,max(stone.damp, wet.x));
	CLEARCOAT = wet.y * 0.92;
	CLEARCOAT_ROUGHNESS = mix(0.25, 0.065, wet.y);
	BACKLIGHT = vec3(0.025,0.011,0.006) * paint.ridge * stone.dry;
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 ray = mat3(INV_VIEW_MATRIX) * reflect(-VIEW, NORMAL);
	vec4 sky = stone_sky_occlusion(world_point, ray, ROUGHNESS);
	vec3 coast_ray = normalize(mat3(wet_coast_from_world) * ray);
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	vec4 foam = wet_rock_reflection(lap.zw, coast_ray, ROUGHNESS, vec2(lap.x, strike.x) * (1.0 - anomaly), basalt_water_y, land_sun_visibility);
	// The near-field reflection replaces this portion of the sky lobe and carries its own water-film Fresnel.
	RADIANCE = vec4(sky.rgb, mix(sky.a, 1.0, foam.a));
	EMISSION = wet_foam_specular(foam, dot(NORMAL, VIEW));
	land_specular = SPECULAR;
	painted_form_strength = mix(0.35, 0.78, smoothstep(0.14, 0.68, ROUGHNESS));
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
	land_coat = vec2(CLEARCOAT, CLEARCOAT_ROUGHNESS);
}
