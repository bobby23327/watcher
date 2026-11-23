shader_type spatial;
render_mode diffuse_burley;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"

varying vec3 terrain_position;

float value_at(vec2 cell) {
	vec3 key = fract(vec3(cell.xyx) * vec3(0.1031, 0.11369, 0.13787));
	key += dot(key, key.yzx + 19.19);
	return fract((key.x + key.y) * key.z);
}

float turf_noise(vec2 point) {
	vec2 cell = floor(point);
	vec2 fraction = fract(point);
	fraction = fraction * fraction * (3.0 - 2.0 * fraction);
	return mix(mix(value_at(cell), value_at(cell + vec2(1.0, 0.0)), fraction.x),
		mix(value_at(cell + vec2(0.0, 1.0)), value_at(cell + 1.0), fraction.x), fraction.y);
}

void vertex() {
	terrain_position = VERTEX;
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
}

void fragment() {
	vec2 xz = terrain_position.xz;
	float weathering = 0.66 * turf_noise(xz * 0.70) + 0.34 * turf_noise(xz * 4.2);
	float fibres = turf_noise(xz * vec2(8.4, 21.0) + turf_noise(xz * 3.2));
	vec3 moss = mix(vec3(0.056, 0.107, 0.029), vec3(0.20, 0.27, 0.072), weathering);
	vec3 surface = moss * (0.72 + 0.53 * fibres);
	vec3 peat = mix(vec3(0.038, 0.030, 0.020), vec3(0.095, 0.091, 0.041), fibres);
	ALBEDO = mix(peat, surface, UV2.x);
	ROUGHNESS = 0.97;
	rain_finish(surface_moisture(rain_face), fibres * 0.52, 0.35, ALBEDO, ROUGHNESS);
}
