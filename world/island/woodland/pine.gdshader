shader_type spatial;
render_mode cull_disabled, diffuse_burley;
#include "res://world/weather/environment_time.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "../materials/coastal_wind.gdshaderinc"

varying vec3 local_point;
varying float needle;

float grain(vec3 point) {
	point = fract(point * vec3(0.1658, 0.123, 0.1547));
	point += dot(point, point.zyx + 27.31);
	return fract((point.x + point.z) * point.y);
}

float bark_noise(vec3 point) {
	vec3 cell = floor(point);
	vec3 t = fract(point);
	t = t * t * (3.0 - 2.0 * t);
	float lower = mix(mix(grain(cell), grain(cell + vec3(1, 0, 0)), t.x),
		mix(grain(cell + vec3(0, 0, 1)), grain(cell + vec3(1, 0, 1)), t.x), t.z);
	cell.y += 1.0;
	float upper = mix(mix(grain(cell), grain(cell + vec3(1, 0, 0)), t.x),
		mix(grain(cell + vec3(0, 0, 1)), grain(cell + vec3(1, 0, 1)), t.x), t.z);
	return mix(lower, upper, t.y);
}

void vertex() {
	local_point = VERTEX;
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	needle = step(0.01, UV2.x);
	vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float gust = 0.46 + 0.54 * coastal_gust(world, ENVIRONMENT_TIME);
	VERTEX += inverse(mat3(MODEL_MATRIX)) * vec3(wind_heading.x, -0.31, wind_heading.y) * (gust * UV2.x * wind_travel);
}

void fragment() {
	float furrow = bark_noise(local_point * vec3(25.0, 3.1, 25.0));
	float peeling = bark_noise(local_point * vec3(9.0, 1.3, 9.0));
	vec3 pigment = clamp(COLOR.rgb, vec3(0.0), vec3(1.0));
	float needle_weight = clamp(needle, 0.0, 1.0);
	vec3 bark = pigment * (0.64 + 0.6 * furrow);
	bark = mix(bark, vec3(0.32, 0.29, 0.235), 0.48 * smoothstep(0.46, 0.78, peeling));
	ALBEDO = mix(bark, pigment, needle_weight);
	BACKLIGHT = pigment * needle_weight * 0.15;
	ROUGHNESS = 0.94;
	rain_finish(mix(surface_moisture(rain_face), rain_ground.x, needle_weight), furrow, mix(0.42, 0.17, needle_weight), ALBEDO, ROUGHNESS);
}
