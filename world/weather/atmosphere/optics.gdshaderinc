const float ATM_PLANET_KM = 6371.0;
const float ATM_TOP_KM = 80.0;
const float ATM_RAYLEIGH_HEIGHT_KM = 8.0;
const float ATM_MIE_HEIGHT_KM = 1.2;
const float ATM_MIE_ASYMMETRY = 0.80;
const float ATM_MIN_HEIGHT_KM = 0.001;
const float ATM_PI = 3.14159265359;
const float ATM_SUN_IRRADIANCE = 7.0;
const vec3 ATM_RAYLEIGH = vec3(0.0058, 0.0135, 0.0331);
const vec3 ATM_MIE_SCATTER = vec3(0.003996);
const vec3 ATM_MIE_EXTINCTION = vec3(0.00444);
const vec3 ATM_OZONE_EXTINCTION = vec3(0.000650, 0.001881, 0.000085);
const ivec2 ATM_TRANSMITTANCE_SIZE = ivec2(160, 48);
const ivec2 ATM_MULTISCATTER_SIZE = ivec2(32, 32);
const ivec2 ATM_SKY_SIZE = ivec2(144, 72);
const ivec2 ATM_AERIAL_ANGLE_SIZE = ivec2(32, 24);
const int ATM_AERIAL_SLICES = 24;
const float ATM_AERIAL_REACH_KM = 112.0;

float atmosphere_cosine_to_unit(float cosine) {
	return 0.5 + 0.5 * sign(cosine) * sqrt(abs(cosine));
}

float atmosphere_unit_to_cosine(float unit) {
	float signed_root = 2.0 * unit - 1.0;
	return signed_root * abs(signed_root);
}

vec2 atmosphere_table_uv(vec2 unit, ivec2 size) {
	return (clamp(unit, vec2(0.0), vec2(1.0)) * (vec2(size) - 1.0) + 0.5) / vec2(size);
}

vec2 atmosphere_sun_uv(float altitude, float solar_cosine, ivec2 size) {
	return atmosphere_table_uv(vec2(atmosphere_cosine_to_unit(solar_cosine),
			sqrt(clamp(altitude / ATM_TOP_KM, 0.0, 1.0))), size);
}

float atmosphere_ground_distance(float altitude, float zenith_cosine) {
	float b = (ATM_PLANET_KM + altitude) * zenith_cosine;
	float c = altitude * (2.0 * ATM_PLANET_KM + altitude);
	float discriminant = b * b - c;
	if (b >= 0.0 || discriminant <= 0.0) { return -1.0; }
	return c / (-b + sqrt(discriminant));
}

float atmosphere_exit_distance(float altitude, float zenith_cosine) {
	float b = (ATM_PLANET_KM + altitude) * zenith_cosine;
	float radial_gap = (ATM_TOP_KM - altitude) * (2.0 * ATM_PLANET_KM + ATM_TOP_KM + altitude);
	float root = sqrt(b * b + radial_gap);
	return b > 0.0 ? radial_gap / max(root + b, ATM_MIN_HEIGHT_KM) : root - b;
}

float atmosphere_path_distance(float altitude, float zenith_cosine) {
	float ground = atmosphere_ground_distance(altitude, zenith_cosine);
	return ground >= 0.0 ? ground : atmosphere_exit_distance(altitude, zenith_cosine);
}

float atmosphere_height_along(float altitude, float zenith_cosine, float distance_km) {
	float radius = ATM_PLANET_KM + altitude;
	float difference = distance_km * (distance_km + 2.0 * radius * zenith_cosine);
	return max(0.0, altitude + difference / (radius + sqrt(max(radius * radius + difference, 1.0))));
}

vec3 atmosphere_density(float altitude) {
	const float ozone_centre_km = 25.0;
	const float ozone_half_width_km = 15.0;
	return vec3(exp(-altitude / ATM_RAYLEIGH_HEIGHT_KM), exp(-altitude / ATM_MIE_HEIGHT_KM),
			max(0.0, 1.0 - abs(altitude - ozone_centre_km) / ozone_half_width_km));
}

vec3 atmosphere_extinction(vec3 density) {
	return ATM_RAYLEIGH * density.x + ATM_MIE_EXTINCTION * density.y + ATM_OZONE_EXTINCTION * density.z;
}

float atmosphere_hg(float cosine, float asymmetry) {
	float weight = max(1.0 + asymmetry * asymmetry - 2.0 * asymmetry * cosine, 0.00001);
	return (1.0 - asymmetry * asymmetry) / (4.0 * ATM_PI * weight * sqrt(weight));
}

vec3 atmosphere_direct_scatter(vec3 density, float cosine) {
	float rayleigh = 3.0 * (1.0 + cosine * cosine) / (16.0 * ATM_PI);
	float mie = atmosphere_hg(cosine, ATM_MIE_ASYMMETRY);
	return ATM_RAYLEIGH * density.x * rayleigh + ATM_MIE_SCATTER * density.y * mie;
}

vec3 atmosphere_scatter_coefficient(vec3 density) {
	return ATM_RAYLEIGH * density.x + ATM_MIE_SCATTER * density.y;
}

vec3 atmosphere_medium_integral(vec3 extinction, vec3 transmittance) {
	return (vec3(1.0) - transmittance) / max(extinction, vec3(0.000001));
}
