shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

#include "res://world/materials/impasto.gdshaderinc"

uniform int rock_type : hint_enum("Basalt", "Intertidal reef", "Magnetite", "Sea cave") = 0;
uniform bool simplified = false;
varying vec3 stone_point;
varying vec3 stone_face;

const vec3 BASALT = vec3(0.087, 0.106, 0.115);
const vec3 SHALE = vec3(0.104, 0.124, 0.106);
const vec3 MAGNETITE = vec3(0.061, 0.075, 0.084);
const vec3 CAVE_STONE = vec3(0.109, 0.118, 0.108);
const vec3 IRON_OXIDE = vec3(0.239, 0.049, 0.023);
const vec3 SALT = vec3(0.186, 0.198, 0.167);

void vertex() {
	stone_point = VERTEX;
	stone_face = NORMAL;
	paint_position = VERTEX / BRUSH_TILE_METRES;
	paint_face = NORMAL;
}

float rock_hash(vec3 p) {
	p = fract(p * vec3(0.1031, 0.1030, 0.0973));
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

float rock_noise(vec3 p) {
	vec3 cell = floor(p);
	vec3 weight = smoothstep(vec3(0.0), vec3(1.0), fract(p));
	const vec2 u = vec2(0.0, 1.0);
	float low = mix(mix(rock_hash(cell), rock_hash(cell + u.yxx), weight.x),
		mix(rock_hash(cell + u.xyx), rock_hash(cell + u.yyx), weight.x), weight.y);
	float high = mix(mix(rock_hash(cell + u.xxy), rock_hash(cell + u.yxy), weight.x),
		mix(rock_hash(cell + u.xyy), rock_hash(cell + u.yyy), weight.x), weight.y);
	return mix(low, high, weight.z);
}

vec3 palette() {
	if (rock_type == 1) return SHALE;
	if (rock_type == 2) return MAGNETITE;
	if (rock_type == 3) return CAVE_STONE;
	return BASALT;
}

float fracture(float phase, float width) {
	float footprint = fwidth(phase);
	return (1.0 - smoothstep(width, width + max(footprint, width * 0.4), abs(fract(phase) - 0.5)))
		* (1.0 - smoothstep(width, width * 7.0, footprint));
}

vec3 mineral_pigment(vec3 p, float mass, float grain, float damp, out float oxide) {
	vec3 stone = palette() * mix(0.69, 1.31, mass);
	float bedding = p.y * (rock_type == 1 ? 2.45 : 0.84) + dot(p.xz, vec2(0.055, 0.037));
	stone *= 1.0 - 0.30 * fracture(bedding + mass * 1.3, 0.044) * (1.0 - clamp(stone_face.y, 0.0, 1.0));
	float salt = (1.0 - smoothstep(0.08, 1.25, abs(p.y - 1.05 + mass - 0.5)))
		* smoothstep(0.49, 0.75, mass * 0.66 + grain * 0.34);
	stone = mix(stone, SALT, salt * (0.64 - 0.31 * damp));
	oxide = 0.0;
	if (rock_type == 2) {
		float fault = dot(p, vec3(0.23, -0.52, 0.16)) + mass * 1.01 + grain * 0.09;
		oxide = fracture(fault, 0.039) * smoothstep(0.28, 0.62, mass + grain * 0.23);
		stone = mix(stone, IRON_OXIDE, oxide * 0.92);
	}
	return stone * mix(0.81, 1.21, grain);
}

void fragment() {
	float face = mix(0.90, 1.12, clamp(stone_face.y, 0.0, 1.0));
	float shade = COLOR.r * (1.0 - COLOR.g) * face;
	float damp = 1.0 - smoothstep(-0.51, 2.9, stone_point.y);
	ALBEDO = palette() * shade * mix(1.0, 0.51, damp);
	ROUGHNESS = mix(0.84, 0.26, damp);
	METALLIC = rock_type == 2 ? 0.45 : 0.025;
	if (!simplified) {
		float mass = rock_noise(stone_point * vec3(0.63, 0.28, 0.63));
		float grain = rock_noise(stone_point * vec3(3.0, 2.7, 3.0));
		damp = 1.0 - smoothstep(-0.55, 2.9, stone_point.y + (mass - 0.5) * 1.8);
		float oxide;
		vec3 pigment = mineral_pigment(stone_point, mass, grain, damp, oxide);
		PaintSample paint = oil_paint();
		ALBEDO = laid_pigment(pigment, paint, mix(0.83, 0.36, damp)) * shade * mix(1.0, 0.51, damp);
		NORMAL = bristle_normal(NORMAL, VIEW_MATRIX * MODEL_MATRIX, paint, mix(1.04, 0.23, damp));
		ROUGHNESS = mix(0.76 + grain * 0.11, 0.15 + paint.ridge * 0.13, damp);
		METALLIC *= 1.0 - oxide * 0.84;
		SPECULAR = mix(0.37, 0.58, damp);
		CLEARCOAT = damp * 0.55;
		CLEARCOAT_ROUGHNESS = 0.19 + paint.ridge * 0.19;
	}
}
