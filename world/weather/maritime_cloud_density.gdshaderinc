uniform sampler2D vapor : repeat_enable, filter_linear_mipmap;
uniform sampler3D billows : repeat_enable, filter_linear;
uniform float squall = 0.0;
uniform float anomaly = 0.0;
uniform float cloud_clock = 0.0;
uniform vec2 cloud_drift = vec2(0.0);
uniform vec2 cirrus_drift = vec2(0.0);
uniform vec4 storm_cell = vec4(0.0); // World X/Z in km, lifecycle opacity, generation seed.
uniform vec2 cell_axis = vec2(1.0, 0.0);
uniform bool compact_cell = false;
uniform vec2 rain_slope = vec2(0.0);

const float EARTH_RADIUS_KM = 6371.0;
const float CLOUD_BASE_KM = 1.15;
const float SQUALL_BASE_KM = 0.65;
const float CLOUD_TOP_KM = 4.25;
const float CLOUD_RANGE_KM = 112.0;
const float EXTINCTION_PER_KM = 21.0;
const float SCUD_RANGE_KM = 22.0;
const float CUMULUS_STEP_KM = 0.145;
const float SCUD_STEP_KM = 0.078;
const vec2 CUMULUS_STEP_LIMITS = vec2(20.0, 82.0);
const vec2 SCUD_STEP_LIMITS = vec2(8.0, 44.0);

#include "res://world/weather/cloud_volume.gdshaderinc"
#include "res://world/weather/mammatus.gdshaderinc"

float cloud_base_km() {
	return mix(CLOUD_BASE_KM, SQUALL_BASE_KM, squall);
}

vec2 deck_heights_km() {
	// A low pendant can enter the scud band or cross the gap above it. March both in one interval.
	return vec2(mammatus_cover > 0.0 ? min(0.25, scud_heights_km().x) : cloud_base_km(), CLOUD_TOP_KM);
}

float cloud_height(float altitude_km) {
	float base_km = cloud_base_km();
	return (altitude_km - base_km) / (CLOUD_TOP_KM - base_km);
}

float cumulus_density(vec3 p) {
	float height = cloud_height(p.y);
	if (height <= 0.0 || height >= 1.0) { return 0.0; }
	vec3 rising = wind_sheared_shape(p, height);
	float bank = maritime_bank(rising.xz);
	if (bank <= 0.12) { return 0.0; }
	vec3 volume_uv = rising * vec3(0.079, 0.129, 0.093);
	vec2 lobes = textureLod(billows, volume_uv, 0.0).rg;
	float billow = mix(lobes.r, lobes.g, 0.12 * height);
	float shape = 0.83 * bank - 0.33 + (0.56 + 0.40 * height) * (billow - 0.50);
	float cap = (0.72 + 0.24 * anomaly) * height * height;
	float base = smoothstep(0.01, 0.16, height + (0.20 + 0.26 * squall) * (billow - 0.5));
	return max(shape - cap, 0.0) * 1.8 * base * (1.0 - smoothstep(0.83, 1.0, height));
}

float cloud_density(vec3 p, vec2 drift) {
	float fair = p.y < cloud_base_km() ? scud_density(p, scud_heights_km(), drift) : cumulus_density(p);
	if (mammatus_cover <= 0.0) { return fair; }
	float cover = mammatus_front(p.xz);
	if (cover <= 0.0) { return fair; }
	return mix(fair, mammatus_density(p), cover);
}
