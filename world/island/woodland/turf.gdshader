shader_type spatial;
render_mode diffuse_burley;
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "res://world/island/tracks/boot_relief.gdshaderinc"

varying vec3 terrain_position;
uniform sampler2D turf_detail : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D turf_slope : filter_linear_mipmap_anisotropic, repeat_enable;
const float TURF_TILE_METRES = 1.05;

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

// The tile stores moss, fallen blades, local pigment and surface height in the same footprint.
vec4 ground_cover(vec2 p, float weathering, out vec2 slope) {
	vec2 drift = vec2(turf_noise(p * 1.43), turf_noise(p * 1.27 + vec2(8.3, 2.1))) - 0.5;
	vec2 uv = (p + 0.11 * drift) / TURF_TILE_METRES;
	vec4 first = texture(turf_detail, uv);
	mat2 rotation = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
	vec2 uv2 = rotation * uv + vec2(0.38, 0.72);
	vec4 second = texture(turf_detail, uv2);
	float blend = smoothstep(0.41, 0.64, weathering);
	vec2 fine = texture(turf_slope, uv).rg * 2.0 - 1.0;
	vec2 turned = transpose(rotation) * (texture(turf_slope, uv2).rg * 2.0 - 1.0);
	slope = mix(fine, turned, blend);
	return mix(first, second, blend);
}

void fragment() {
	vec2 xz = terrain_position.xz;
	float weathering = 0.66 * turf_noise(xz * 0.70) + 0.34 * turf_noise(xz * 4.2);
	vec2 slope;
	vec2 tilt = vec2(0.14, -0.17);
	vec4 cover = ground_cover(xz + terrain_position.y * tilt, weathering, slope);
	float fringe = smoothstep(0.0, 0.10, UV.x);
	float green_cover = clamp(UV2.x, 0.0, 1.0);
	float exposure = clamp(UV2.y, 0.0, 1.0);
	float moss = smoothstep(0.12, 0.84, cover.r + 0.14 * fringe - exposure * 0.19) * green_cover;
	float litter = smoothstep(0.10, 0.86, cover.g) * mix(0.34, 1.0, green_cover);
	vec3 peat = mix(vec3(0.054, 0.041, 0.024), vec3(0.17, 0.13, 0.074), cover.b);
	vec3 green = mix(vec3(0.067, 0.099, 0.042), vec3(0.212, 0.263, 0.097), cover.b);
	green = mix(green, green * vec3(1.17, 0.89, 0.75), exposure);
	vec3 straw = mix(vec3(0.17, 0.12, 0.059), vec3(0.42, 0.33, 0.16), cover.b);
	ALBEDO = mix(mix(peat, green, moss), straw, litter) * (0.85 + 0.28 * weathering);
	float wet = surface_moisture(rain_face);
	ROUGHNESS = mix(mix(0.83, 0.93, moss), 0.97, litter);
	rain_finish(wet * (1.0 - 0.48 * moss) * (1.0 - 0.66 * litter), 1.0 - cover.a, 0.38, ALBEDO, ROUGHNESS);
	vec3 world = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	vec3 print_relief = ground_print(world, false, 0.24, cover.b - 0.5, max(fwidth(xz.x), fwidth(xz.y))) * green_cover;
	float pressed = clamp(print_relief.y, 0.0, 1.0);
	vec3 gradient = mat3(VIEW_MATRIX) * MODEL_NORMAL_MATRIX * vec3(slope.x, dot(slope, tilt), slope.y);
	vec3 fibre_normal = normalize(NORMAL - (gradient - NORMAL * dot(gradient, NORMAL)) * (1.0 - 0.70 * pressed));
	NORMAL = relief_normal(VERTEX, fibre_normal, print_relief.x);
	ALBEDO = mix(ALBEDO, peat * 0.61, pressed * 0.87);
	ROUGHNESS = mix(ROUGHNESS, min(ROUGHNESS, 0.54 - 0.26 * wet), pressed);
}
