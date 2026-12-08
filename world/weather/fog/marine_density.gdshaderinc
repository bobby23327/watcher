#include "res://world/weather/fog/fog_extent.gdshaderinc"
#include "res://world/weather/fog/density_scale.gdshaderinc"
uniform sampler3D water_vapor : repeat_enable, filter_linear;
uniform sampler3D density_grid : repeat_disable, filter_linear;
uniform float enable_grid = 0.0;
uniform vec3 wind_phase = vec3(0.0);
uniform vec3 noise_scale_per_metre = vec3(0.023, 0.052, 0.031);
uniform vec2 marine_air = vec2(0.0);
uniform vec2 grid_extinction = vec2(0.058, 0.135);
uniform float calm_extinction_ratio = 0.46;

const float GLAZING_RADIUS_M = 3.40;
const float LANTERN_FLOOR_M = 12.02;
const float OPEN_DOOR_HEAD_M = 14.15;
const float SEA_LEVEL_M = -22.0;
const vec3 LANTERN_FLOW_CENTRE_M = vec3(0.0, 14.27, 0.0);
const vec3 LANTERN_FLOW_EXTENT_M = vec3(12.0, 8.0, 12.0);
const vec2 NEAR_TOWER_AEROSOL_PER_METRE = vec2(0.004, 0.018);
const vec2 SPRAY_FALLOFF_RADIUS_M = vec2(13.0, 30.0);

float sea_banks(vec3 world) {
	vec3 parcel = world * noise_scale_per_metre - wind_phase;
	vec3 eddy = vec3(textureLod(water_vapor, parcel.yzx, 0.0).r,
		textureLod(water_vapor, parcel.zxy + 0.31, 0.0).r, textureLod(water_vapor, parcel, 0.0).r) - 0.5;
	vec3 rolled = parcel + eddy * 0.48;
	float bank = textureLod(water_vapor, rolled, 0.0).r;
	float filament = textureLod(water_vapor, rolled * 3.0 + 0.39, 0.0).r;
	return smoothstep(0.30, 0.75, bank * 0.74 + filament * 0.26);
}

float room_exchange(vec3 local, float radius) {
	float outside = smoothstep(GLAZING_RADIUS_M - 0.28, GLAZING_RADIUS_M + 0.16, radius);
	float above_roof = smoothstep(17.3, 18.0, local.y);
	float doorway = 1.0 - smoothstep(0.52, 1.12, abs(local.x));
	float height = smoothstep(LANTERN_FLOOR_M, LANTERN_FLOOR_M + 0.42, local.y)
		* (1.0 - smoothstep(OPEN_DOOR_HEAD_M - 0.12, OPEN_DOOR_HEAD_M + 0.85, local.y));
	float inlet = doorway * height * smoothstep(-1.2, 2.7, local.z);
	return mix(inlet * mix(0.27, 0.85, marine_air.x), 1.0, max(outside, above_roof));
}

float marine_bank_density(vec3 world, float altitude, float radius, float envelope) {
	if (envelope <= 0.0) { return 0.0; }
	float sea_layer = 1.0 - smoothstep(SEA_LEVEL_M + 1.0, SEA_LEVEL_M + 30.0, altitude);
	float banks = sea_banks(world);
	float spray = mix(0.0018, 0.005, marine_air.x) + banks * banks * mix(0.033, 0.096, marine_air.x);
	float outer_air = mix(1.0, 0.45, smoothstep(18.0, 65.0, radius));
	return envelope * (0.64 + 0.36 * sea_layer) * spray * outer_air;
}

float marine_density(vec3 world, vec3 local) {
	float radius = length(local.xz);
	float coast = (1.0 - smoothstep(COASTAL_FOG_RADIUS_M.x, COASTAL_FOG_RADIUS_M.y, radius))
		* smoothstep(SEA_LEVEL_M - 2.0, SEA_LEVEL_M + 1.5, local.y)
		* (1.0 - smoothstep(19.0, 34.0, local.y));
	float density = marine_bank_density(world, local.y, radius, coast * room_exchange(local, radius));
	vec3 cell = local - LANTERN_FLOW_CENTRE_M;
	float grid_mix = enable_grid * (1.0 - smoothstep(3.5, 5.5, max(abs(cell.x), abs(cell.z))))
		* (1.0 - smoothstep(2.2, 3.5, abs(cell.y)));
	if (grid_mix > 0.0) {
		float inlet = textureLod(density_grid, cell / LANTERN_FLOW_EXTENT_M + 0.5, 0.0).r;
		density = mix(density, inlet * mix(grid_extinction.x, grid_extinction.y, marine_air.x), grid_mix);
	}
	float open_air = smoothstep(GLAZING_RADIUS_M - 0.3, GLAZING_RADIUS_M + 0.15, radius);
	float spray_air = 1.0 - smoothstep(SPRAY_FALLOFF_RADIUS_M.x, SPRAY_FALLOFF_RADIUS_M.y, radius);
	float sea_spray = mix(NEAR_TOWER_AEROSOL_PER_METRE.x, NEAR_TOWER_AEROSOL_PER_METRE.y, marine_air.x)
		* open_air * spray_air;
	return marine_fog_scale * (density + coast * sea_spray) * mix(1.0, calm_extinction_ratio, marine_air.y);
}
