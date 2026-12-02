shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#include "res://world/voyage/legacy_watch/ecology/datum.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
// The shared land light evaluates the rock's backlighting with its clearcoat branch.
#define LAND_CLEARCOAT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"
#include "res://world/island/materials/stone_reflection.gdshaderinc"
#include "res://world/ecology/coastal_rock.gdshaderinc"

instance uniform float anomaly : hint_range(0.0, 1.0) = 0.0;
uniform mat4 wet_coast_from_world;
varying vec3 point;
varying vec3 face;
varying vec3 coast_point;
const float RIVULETS_PER_M = 6.3;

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
	coast_point = (wet_coast_from_world * world).xyz;
	paint_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	point = VERTEX;
	face = NORMAL;
}

vec3 basalt_pigment(float dry, float wetness, float body, float wash) {
	vec3 wet = vec3(0.006,0.012,0.017);
	vec3 stone = vec3(0.071,0.091,0.104);
	return mix(wet,stone,dry*(1.0-wetness)) * (0.65+body*0.47+wash*0.19);
}

vec3 mineral_coat(vec3 stone, float body, float wash, float dry, float top, float salt, float ridge) {
	float lichen = smoothstep(0.54, 0.79, body * 0.55 + wash * 0.45) * dry * top;
	stone = mix(stone, vec3(0.167, 0.170, 0.101), lichen * 0.72);
	vec3 weathered_mineral = stone * 1.12 + vec3(0.025, 0.023, 0.018);
	return mix(stone, weathered_mineral, salt * ridge * 0.60);
}

float basalt_seams(vec3 p, float body) {
	float strata = abs(fract(p.y * 1.05 + body * 1.05 + p.x * 0.055 + p.z * 0.037) - 0.5);
	return 1.0 - smoothstep(0.02, 0.09, strata);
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

StoneFace coastal_minerals(PaintSample paint, float tint) {
	float body = field(point * vec3(0.46, 0.39, 0.46));
	float wash = field(point * vec3(1.68, 0.19, 1.68));
	float seams = basalt_seams(point, body);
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
	float stream = dot(coast_point, across) * RIVULETS_PER_M + relief * 0.7;
	float drain = dot(coast_point, downhill);
	float bead = sin(TAU * (0.92 * drain + 0.38 * stream));
	float ribs = sin(TAU * stream + 0.55 * bead);
	vec3 slope = across * (0.065 * ribs) + downhill * (0.025 * bead);
	return normalize(normal - mat3(view) * (inverse(mat3(wet_coast_from_world)) * slope) * (flow * pitch * resolved));
}

void finish_basalt_surface(PaintSample paint, StoneFace stone, vec3 normal, inout vec3 pigment, inout float roughness, inout vec3 detail_normal, mat3 view) {
	float wet_roughness = mix(0.08, 0.24, stone.tide) + 0.06 * paint.ridge;
	float damp = stone.damp * (1.0 - stone.salt);
	roughness = mix(mix(0.59, 0.85, max(stone.salt, paint.ridge)), wet_roughness, damp);
	living_rock(coast_point, normal, stone.seams, rain_ground.y, false, pigment, roughness, detail_normal, view);
	rain_finish(surface_moisture(normal), clamp(0.62 * stone.wash + 0.38 * stone.seams, 0.0, 1.0), 0.40, pigment, roughness);
}

void paint_basalt(PaintSample fine, vec3 rock, float moisture, mat4 view, inout vec3 normal, out vec3 albedo) {
	const float BASALT_BRUSH_TILE_M = 6.4;
	PaintSample coat = broad_oil_paint(BASALT_BRUSH_TILE_M);
	albedo = laid_pigment(broken_color(rock, fine.pigment), coat, mix(0.94, 0.62, moisture));
	normal = bristle_normal(normal, view, fine, mix(1.15, 0.29, moisture));
	normal = bristle_normal(normal, view, coat, mix(0.52, 0.18, moisture));
}

void fragment() {
	PaintSample paint = oil_paint();
	StoneFace stone = coastal_minerals(paint, COLOR.r);
	float film = (0.4 + 0.6 * sin(stone.wash * 10.0 + dot(NORMAL, VIEW) * 4.0)) * anomaly;
	float damp = stone.damp * (1.0 - stone.salt);
	paint_basalt(paint, stone.rock, damp, VIEW_MATRIX, NORMAL, ALBEDO);
	float runoff = smoothstep(0.38, 0.94, surface_moisture(rain_face));
	NORMAL = runoff_normal(NORMAL, VIEW_MATRIX, runoff, stone.wash, length(fwidth(coast_point)));
	ALBEDO += film * vec3(0.029, 0.006, 0.076);
	METALLIC = 0.03 + anomaly*0.17;
	finish_basalt_surface(paint, stone, rain_face, ALBEDO, ROUGHNESS, NORMAL, mat3(VIEW_MATRIX));
	SPECULAR = mix(0.36, 0.57, stone.damp);
	CLEARCOAT = 0.0;
	CLEARCOAT_ROUGHNESS = 0.25;
	BACKLIGHT = vec3(0.025,0.011,0.006) * paint.ridge * stone.dry;
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 ray = mat3(INV_VIEW_MATRIX) * reflect(-VIEW, NORMAL);
	RADIANCE = stone_sky_occlusion(world_point, ray, ROUGHNESS);
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point, 0.0);
	land_specular = SPECULAR;
	land_coat = vec2(CLEARCOAT, CLEARCOAT_ROUGHNESS);
}
