uniform sampler2D vapor : repeat_enable, filter_linear_mipmap;
uniform sampler3D billows : repeat_enable, filter_linear_mipmap;
uniform float squall = 0.0;
uniform float anomaly = 0.0;
uniform float cloud_clock = 0.0;
uniform vec2 cloud_drift = vec2(0.0);
uniform vec2 cirrus_drift = vec2(0.0);
uniform vec4 storm_cell = vec4(0.0); // World X/Z in km, lifecycle opacity, generation seed.
uniform vec2 cell_axis = vec2(1.0, 0.0);
uniform bool compact_cell = false;
uniform vec2 rain_slope = vec2(0.0);

// A shorter visual radius brings the offshore cloud bank into the island's visible range.
const float CLOUD_CURVATURE_RADIUS_KM = 300.0;
const float SEA_CURVATURE_RADIUS_KM = 6371.0;
const float CLOUD_BASE_KM = 1.15;
const float SQUALL_BASE_KM = 0.65;
const float CLOUD_TOP_KM = 4.25;
const float CLOUD_RANGE_KM = 40.0;
const float EXTINCTION_PER_KM = 21.0;
const float SCUD_RANGE_KM = 12.0;
const float CUMULUS_STEP_KM = 0.18;
const float SCUD_STEP_KM = 0.10;
const vec2 CUMULUS_STEP_LIMITS = vec2(16.0, 44.0);
const vec2 SCUD_STEP_LIMITS = vec2(6.0, 24.0);
const float CLOUD_SHAPE_BASE_LOD = 0.0;

#include "res://world/weather/cloud_volume.gdshaderinc"
#include "res://world/weather/mammatus.gdshaderinc"

float cloud_base_km() {
	return mix(CLOUD_BASE_KM, SQUALL_BASE_KM, squall);
}

vec2 deck_segment(vec3 eye, vec3 ray, out bool joined_scud) {
	joined_scud = false;
	if (mammatus_cover > 0.0 || mammatus_patch_count > 0) {
		// A low pendant can cross the gap above the scud. Use a single interval only on affected rays.
		vec2 heights = vec2(min(0.25, scud_heights_km().x), CLOUD_TOP_KM);
		vec2 span = cloud_ray_segment(eye, ray, heights, CLOUD_RANGE_KM);
		joined_scud = mammatus_crosses_ray(eye, ray, span);
		if (joined_scud) { return span; }
	}
	return cloud_ray_segment(eye, ray, vec2(cloud_base_km(), CLOUD_TOP_KM), CLOUD_RANGE_KM);
}

float cloud_height(float altitude_km) {
	float base_km = cloud_base_km();
	return (altitude_km - base_km) / (CLOUD_TOP_KM - base_km);
}

float cumulus_density(vec3 p, float shape_lod) {
	float height = cloud_height(p.y);
	if (height <= 0.0 || height >= 1.0) { return 0.0; }
	vec3 rising = wind_sheared_shape(p, height);
	float bank = maritime_bank(rising.xz);
	if (bank <= 0.12) { return 0.0; }
	vec3 volume_uv = rising * vec3(0.079, 0.129, 0.093);
	vec2 lobes = textureLod(billows, volume_uv, shape_lod).rg;
	// Broad updrafts build towers inside a bank. Smaller billows scallop their shoulders and bases.
	float updraft = smoothstep(0.26, 0.73, lobes.r);
	float billow = lobes.r - 0.5 + 0.32 * (lobes.g - 0.5);
	float shape = 0.83 * bank - 0.33 + (0.66 + 0.45 * height) * billow;
	float cap = (mix(0.96, 0.55, updraft) + 0.24 * anomaly) * height * height;
	float base = smoothstep(0.0, 0.13, height + (0.30 + 0.24 * squall) * billow);
	return max(shape - cap, 0.0) * 1.8 * base * (1.0 - smoothstep(0.83, 1.0, height));
}

float ordinary_cloud_density(vec3 p, vec2 drift, float shape_lod) {
	return p.y < cloud_base_km()
			? scud_density(p, scud_heights_km(), drift, shape_lod)
			: cumulus_density(p, shape_lod);
}

float cloud_density(vec3 p, vec2 drift, float shape_lod) {
	float cover = mammatus_front(p.xz);
	if (cover >= 1.0) { return mammatus_density(p); }
	float fair = ordinary_cloud_density(p, drift, shape_lod);
	if (cover <= 0.0) { return fair; }
	return mix(fair, mammatus_density(p), cover);
}

float cloud_density(vec3 p, vec2 drift) {
	return cloud_density(p, drift, CLOUD_SHAPE_BASE_LOD);
}
