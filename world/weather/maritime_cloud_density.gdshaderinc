uniform sampler2D vapor : repeat_enable, filter_linear_mipmap;
uniform sampler3D billows : repeat_enable, filter_linear;
uniform float squall = 0.0;
uniform float anomaly = 0.0;
uniform float cloud_clock = 0.0;

const float EARTH_RADIUS_KM = 6371.0;
const float CLOUD_BASE_KM = 1.15;
const float SQUALL_BASE_KM = 0.65;
const float CLOUD_TOP_KM = 4.25;
const float CLOUD_RANGE_KM = 112.0;
const float EXTINCTION_PER_KM = 21.0;
const vec2 WIND_KM_PER_SECOND = vec2(0.010, -0.0035);

#include "res://world/weather/cloud_volume.gdshaderinc"

float cloud_base_km() {
	return mix(CLOUD_BASE_KM, SQUALL_BASE_KM, squall);
}

float cloud_height(float altitude_km) {
	float base_km = cloud_base_km();
	return (altitude_km - base_km) / (CLOUD_TOP_KM - base_km);
}

float cloud_density(vec3 p) {
	float height = cloud_height(p.y);
	if (height <= 0.0 || height >= 1.0) { return 0.0; }
	vec2 weather_uv = p.xz * vec2(0.014, 0.019) + vec2(0.31, 0.63);
	float banks = smoothstep(0.32, 0.72, textureLod(vapor, weather_uv, 0.0).r);
	float sea_break = 1.0 - smoothstep(2.0, 7.0, length(p.xz - vec2(1.4, 2.9)));
	float coverage = 0.68 * banks - 0.27 * sea_break * (1.0 - squall);
	vec3 volume_uv = wind_sheared_shape(p, height) * vec3(0.117, 0.138, 0.14);
	float billow = textureLod(billows, volume_uv, 0.0).r;
	float shape = coverage + 0.98 * billow - 0.83 + 0.18 * squall - 0.065 * anomaly;
	float cap = (0.53 + 0.32 * anomaly) * height * height;
	float base = smoothstep(0.01, 0.13, height + (0.065 + 0.34 * squall) * (billow - 0.5));
	return max(shape - cap, 0.0) * 1.8 * base * (1.0 - smoothstep(0.83, 1.0, height));
}
