shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#define LAND_CLEARCOAT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"
#include "res://world/island/materials/stone_reflection.gdshaderinc"
#include "res://world/weather/shore_impact/coast_wet_surface.gdshaderinc"

instance uniform float anomaly : hint_range(0.0, 1.0) = 0.0;
varying vec3 point;
varying vec3 face;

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
	return mix(stone, vec3(0.38, 0.44, 0.45), salt * ridge * 0.62);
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

void fragment() {
	PaintSample paint = oil_paint();
	StoneFace stone = coastal_minerals(paint, COLOR.r);
	float flowing = seawater_film(wet_coast_point);
	float film = (0.4 + 0.6 * sin(stone.wash * 10.0 + dot(NORMAL, VIEW) * 4.0)) * anomaly;
	float damp = stone.damp * (1.0 - stone.salt);
	NORMAL = bristle_normal(NORMAL, VIEW_MATRIX, paint, mix(1.15, 0.29, max(damp, flowing)));
	ALBEDO = broken_color(stone.rock, paint.pigment) + film * vec3(0.029, 0.006, 0.076);
	METALLIC = 0.03 + anomaly*0.17;
	// Exposed, damp basalt scatters the sky more broadly than a flowing sheet of water.
	float wet_roughness = mix(0.08, 0.24, stone.tide) + 0.06 * paint.ridge;
	ROUGHNESS = mix(mix(0.59,0.85,max(stone.salt,paint.ridge)),wet_roughness,damp);
	SPECULAR = mix(0.36,0.57,max(stone.damp, flowing));
	CLEARCOAT = flowing * 0.92;
	CLEARCOAT_ROUGHNESS = mix(0.25, 0.085, flowing);
	BACKLIGHT = vec3(0.025,0.011,0.006) * paint.ridge * stone.dry;
	rain_finish(surface_moisture(rain_face), clamp(0.62 * stone.wash + 0.38 * stone.seams, 0.0, 1.0), 0.40, ALBEDO, ROUGHNESS);
	coat_with_seawater(flowing, ALBEDO, ROUGHNESS);
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	RADIANCE = stone_sky_occlusion(world_point, mat3(INV_VIEW_MATRIX) * reflect(-VIEW, NORMAL), ROUGHNESS);
	land_sun_visibility = solar_cloud_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	land_coat = vec2(CLEARCOAT, CLEARCOAT_ROUGHNESS);
}
