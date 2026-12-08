uniform sampler2D vapor : repeat_enable, filter_linear_mipmap;
uniform sampler3D billows : repeat_enable, filter_linear_mipmap;
uniform float squall = 0.0;
uniform float anomaly = 0.0;
uniform float cloud_clock = 0.0;
uniform vec2 cloud_chart_origin_km = vec2(0.0);
uniform vec2 cloud_drift = vec2(0.0);
uniform vec2 cirrus_drift = vec2(0.0);
uniform vec4 storm_cell = vec4(0.0); // World X/Z in km, lifecycle opacity, generation seed.
uniform vec2 cell_axis = vec2(1.0, 0.0);
uniform bool compact_cell = false;
uniform vec2 rain_slope = vec2(0.0);
uniform bool legacy_precipitation_enabled = true;

// A shorter visual radius brings the offshore cloud bank into the island's visible range.
const float CLOUD_CURVATURE_RADIUS_KM = 300.0;
const float SEA_CURVATURE_RADIUS_KM = 6371.0;
const vec2 CUMULUS_FAIR_HEIGHTS_KM = vec2(0.70, 2.65);
const vec2 CUMULUS_SQUALL_HEIGHTS_KM = vec2(0.65, 4.25);
const vec2 FAIR_CUMULUS_CELL_KM = vec2(6.0, 5.0);
const vec3 CUMULUS_BILLOW_UV_PER_KM = vec3(0.079, 0.129, 0.093);
const float CUMULUS_BILLOW_FINE_WEIGHT = 0.32;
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

vec2 cumulus_heights_km() {
	return mix(CUMULUS_FAIR_HEIGHTS_KM, CUMULUS_SQUALL_HEIGHTS_KM, squall);
}

vec2 deck_segment(vec3 eye, vec3 ray, out bool joined_scud) {
	joined_scud = false;
	vec2 heights = cumulus_heights_km();
	if (mammatus_cover > 0.0 || mammatus_patch_count > 0) {
		// A low pendant can cross the gap above the scud. Use a single interval only on affected rays.
		vec2 joined = vec2(min(0.25, scud_heights_km().x), max(heights.y, MAMMATUS_TOP_KM));
		vec2 span = cloud_ray_segment(eye, ray, joined, CLOUD_RANGE_KM);
		joined_scud = mammatus_crosses_ray(eye, ray, span);
		if (joined_scud) { return span; }
	}
	return cloud_ray_segment(eye, ray, heights, CLOUD_RANGE_KM);
}

float cloud_height(float altitude_km) {
	vec2 heights = cumulus_heights_km();
	return (altitude_km - heights.x) / (heights.y - heights.x);
}

float cumulus_lobe(vec2 offset, float height, vec2 radii, float top) {
	vec3 point = vec3(offset / radii, (height / top - 0.28) / 0.72);
	return dot(point, point);
}

float fair_cumulus(vec3 p, float height, float bank, float billow) {
	// Each cell carries a rising column and two lower shoulders. Their envelope
	// vanishes at the boundary as the wind advects the whole formation.
	vec2 grid = vec2(0.92 * p.x + 0.38 * p.z, 0.92 * p.z - 0.38 * p.x) / FAIR_CUMULUS_CELL_KM;
	grid += 0.17 * sin(grid.yx * vec2(2.2, 1.7));
	vec2 cell = floor(grid);
	vec2 coord = fract(grid) - 0.5;
	vec3 seed = fract(cell.xyx * vec3(0.1031, 0.11369, 0.13787));
	seed += dot(seed, seed.yzx + 19.19);
	seed = fract((seed.xxy + seed.yzz) * seed.zyx);
	float base_height = 0.025 + 0.12 * seed.y;
	float rise = height - base_height;
	float crown = 0.40 + 0.43 * bank + 0.12 * (seed.x - 0.5);
	vec2 axis = normalize(vec2(1.0, seed.z * 1.6 - 0.8));
	vec2 along = vec2(dot(coord, axis), dot(coord, vec2(-axis.y, axis.x)));
	along = along * mix(0.88, 1.26, seed.x) + (seed.yz - 0.5) * 0.17;
	along.x -= rise * (seed.z - 0.5) * 0.22;
	float core = cumulus_lobe(along, rise, vec2(0.22, 0.23), crown);
	float left = cumulus_lobe(along + vec2(0.18, 0.04), rise, vec2(0.19, 0.20), crown * (0.53 + 0.22 * seed.z));
	float right = cumulus_lobe(along - vec2(0.21, 0.08), rise, vec2(0.16, 0.17), crown * (0.37 + 0.27 * seed.y));
	float outline = min(core, min(left, right));
	float fold = smoothstep(-0.10, 0.12, billow) - 0.5;
	float envelope = 0.81 + 0.28 * bank + 1.30 * billow + 0.21 * fold - outline;
	float margin = 1.0 - smoothstep(0.40, 0.50, max(abs(coord.x), abs(coord.y)));
	float base = smoothstep(-0.035, 0.17, rise + 0.23 * billow);
	float condensed = smoothstep(0.0, 0.14, envelope) * (0.14 + 0.82 * max(0.0, envelope));
	return condensed * margin * base * smoothstep(0.15, 0.63, bank);
}

float cumulus_billow_relief(vec2 centered_lobes) {
	return centered_lobes.x + CUMULUS_BILLOW_FINE_WEIGHT * centered_lobes.y;
}

float cumulus_body(vec3 rising, float height, float bank, float shape_lod) {
	if (bank <= 0.12) { return 0.0; }
	vec3 volume_uv = rising * CUMULUS_BILLOW_UV_PER_KM;
	vec2 lobes = textureLod(billows, volume_uv, shape_lod).rg;
	// Broad updrafts build towers inside a bank. Smaller billows scallop their shoulders and bases.
	float updraft = smoothstep(0.26, 0.73, lobes.r);
	float billow = cumulus_billow_relief(lobes - 0.5);
	float shape = 0.83 * bank - 0.33 + (0.66 + 0.45 * height) * billow;
	float cap = (mix(0.96, 0.55, updraft) + 0.24 * anomaly) * height * height;
	float base = smoothstep(0.0, 0.13, height + (0.30 + 0.24 * squall) * billow);
	float deck = max(shape - cap, 0.0) * 1.8 * base * (1.0 - smoothstep(0.83, 1.0, height));
	float fair = (1.0 - squall) * (1.0 - anomaly);
	return fair > 0.0 ? mix(deck, fair_cumulus(rising, height, bank, billow), fair) : deck;
}

float cumulus_density(vec3 p, float shape_lod) {
	float height = cloud_height(p.y);
	if (height <= 0.0 || height >= 1.0) { return 0.0; }
	vec3 rising = wind_sheared_shape(p, height);
	return cumulus_body(rising, height, maritime_bank(rising.xz), shape_lod);
}

// The moisture mask varies over kilometres, so light probes reuse the value at the sample they shade.
float cumulus_density(vec3 p, float shape_lod, float bank) {
	float height = cloud_height(p.y);
	if (height <= 0.0 || height >= 1.0) { return 0.0; }
	return cumulus_body(wind_sheared_shape(p, height), height, bank, shape_lod);
}

float sample_bank(vec3 p, out CloudWindShear shear, out float height) {
	height = cloud_height(p.y);
	shear = height > 0.0 && height < 1.0 ? cloud_wind_shear(p, height) : CloudWindShear(p.xz, 0.0, 0.0);
	return maritime_bank(shear.xz);
}

float ordinary_cloud_density(vec3 p, vec2 drift, float shape_lod) {
	return p.y < cumulus_heights_km().x
			? scud_density(p, scud_heights_km(), drift, shape_lod)
			: cumulus_density(p, shape_lod);
}

float ordinary_cloud_density(vec3 p, vec2 drift, float shape_lod, float bank) {
	return p.y < cumulus_heights_km().x
			? scud_density(p, scud_heights_km(), drift, shape_lod, bank)
			: cumulus_density(p, shape_lod, bank);
}

float with_mammatus(vec3 p, float ordinary, float cover) {
	if (cover <= 0.0) { return ordinary; }
	return mix(ordinary, mammatus_density(p), cover);
}

float cloud_density(vec3 p, vec2 drift, float shape_lod) {
	float cover = mammatus_front(p.xz);
	if (cover >= 1.0) { return mammatus_density(p); }
	return with_mammatus(p, ordinary_cloud_density(p, drift, shape_lod), cover);
}

float cloud_density(vec3 p, vec2 drift, float shape_lod, float bank) {
	float cover = mammatus_front(p.xz);
	if (cover >= 1.0) { return mammatus_density(p); }
	return with_mammatus(p, ordinary_cloud_density(p, drift, shape_lod, bank), cover);
}

float deck_density(vec3 p, vec2 drift, float shape_lod, float bank, CloudWindShear shear, float height) {
	if (p.y < cumulus_heights_km().x) { return scud_density(p, scud_heights_km(), drift, shape_lod, bank); }
	if (height <= 0.0 || height >= 1.0) { return 0.0; }
	return cumulus_body(wind_sheared_shape(p.y, shear), height, bank, shape_lod);
}

float cloud_density(vec3 p, vec2 drift, float shape_lod, float bank, float cover, CloudWindShear shear, float height) {
	if (cover >= 1.0) { return mammatus_density(p); }
	return with_mammatus(p, deck_density(p, drift, shape_lod, bank, shear, height), cover);
}

float cloud_density(vec3 p, vec2 drift) {
	return cloud_density(p, drift, CLOUD_SHAPE_BASE_LOD);
}
