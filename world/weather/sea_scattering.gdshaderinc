uniform vec3 sea_scatter_to_sun = vec3(-0.855, 0.362, -0.371);
uniform vec4 sea_scatter_irradiance = vec4(1.27, 0.704, 0.375, 0.70);
uniform float sea_reference_optics : hint_range(0.0, 1.0) = 1.0;
uniform vec3 aurora_ambient = vec3(0.0);

const vec3 SEA_EXTINCTION_PER_M = vec3(0.76, 0.31, 0.17);
const vec3 SEA_CLEAR_SCATTER = vec3(0.026, 0.185, 0.255);
const vec3 SEA_AERATED_SCATTER = vec3(0.16, 0.30, 0.34);
const vec3 SEA_STORM_CREST_SCATTER = vec3(0.038, 0.32, 0.34);
const vec2 SEA_CREST_HEIGHT_RANGE = vec2(-0.12, 1.08);
const vec2 SEA_CREST_COMPRESSION_RANGE = vec2(0.015, 0.21);
const vec2 SEA_TROUGH_CREST_PATH_M = vec2(9.0, 0.72);
const vec2 SEA_TROUGH_CREST_SKY_EXPOSURE = vec2(0.014, 0.28);
const float SEA_PHASE_ANISOTROPY = 0.53;
const float SEA_SCATTER_WRAP = 0.72;
const float SEA_NORMAL_INCIDENCE_REFLECTANCE = 0.0204;
const float SEA_REFRACTIVE_INDEX = 1.333;

const vec3 SEA_WATER_ABSORPTION_PER_M = vec3(0.46, 0.122, 0.050);
const vec3 SEA_WATER_SCATTERING_PER_M = vec3(0.016, 0.029, 0.029);
const vec3 SEA_STORM_ABSORPTION_PER_M = vec3(0.06, 0.036, 0.066);
const vec3 SEA_STORM_SCATTERING_PER_M = vec3(0.014, 0.024, 0.018);
const float SEA_AIR_BUBBLE_SCATTERING_PER_M = 0.36;
const float SEA_SKY_SCATTER_GAIN = 0.145;
const float SEA_SUN_SCATTER_GAIN = 0.27;
const float SEA_DIFFUSE_ENTRY_COSINE = 0.72;
const float SEA_MIN_SOLAR_ENTRY_COSINE = 0.20;

struct SeaMedium {
	vec3 absorption;
	vec3 scattering;
};

SeaMedium sea_water_medium(float storm, float aeration) {
	return SeaMedium(SEA_WATER_ABSORPTION_PER_M + SEA_STORM_ABSORPTION_PER_M * storm,
			SEA_WATER_SCATTERING_PER_M + SEA_STORM_SCATTERING_PER_M * storm
			+ aeration * SEA_AIR_BUBBLE_SCATTERING_PER_M);
}

float sea_thin_crest(float height, float compression) {
	float elevation = smoothstep(SEA_CREST_HEIGHT_RANGE.x, SEA_CREST_HEIGHT_RANGE.y, height);
	float pinching = smoothstep(SEA_CREST_COMPRESSION_RANGE.x, SEA_CREST_COMPRESSION_RANGE.y, compression);
	return elevation * mix(0.48, 1.0, pinching);
}

float sea_forward_scatter(float cosine) {
	// Normalize the Henyey–Greenstein lobe at its forward maximum to keep bright sun bounded.
	float g = SEA_PHASE_ANISOTROPY;
	float min_distance = 1.0 - g;
	float inv_distance = inversesqrt(1.0 + g * g - 2.0 * g * clamp(cosine, -1.0, 1.0));
	float normalized = min_distance * inv_distance;
	return normalized * normalized * normalized;
}

float sea_surface_transmission(float normal_to_eye) {
	float edge = 1.0 - clamp(normal_to_eye, 0.0, 1.0);
	float edge_sq = edge * edge;
	return (1.0 - SEA_NORMAL_INCIDENCE_REFLECTANCE) * (1.0 - edge_sq * edge_sq * edge);
}

vec3 sea_lamp_column_scatter(SeaMedium medium, float column_m) {
	const float SCATTER_DEPTH_M = 4.0;
	const float LAMP_SCATTER_GAIN = 1.1;
	// Integrate incoming and outgoing extinction over the near-surface layer once per pixel.
	float round_trip_m = 2.0 * clamp(column_m, 0.0, SCATTER_DEPTH_M);
	vec3 extinction = medium.absorption + medium.scattering;
	return LAMP_SCATTER_GAIN * (medium.scattering / extinction) * (vec3(1.0) - exp(-extinction * round_trip_m));
}

float sea_lamp_surface_transfer(vec2 cosines) {
	return cosines.x * sea_surface_transmission(cosines.x) * sea_surface_transmission(cosines.y);
}

float sea_rough_fresnel(float normal_to_eye, float roughness, float optical_blend) {
	float cosine = clamp(normal_to_eye, 0.0, 1.0);
	float edge = 1.0 - cosine;
	float edge_sq = edge * edge;
	float grazing = max(1.0 - roughness, SEA_NORMAL_INCIDENCE_REFLECTANCE);
	float schlick = edge_sq * edge_sq * edge;
	if (optical_blend <= 0.0) return mix(SEA_NORMAL_INCIDENCE_REFLECTANCE, grazing, schlick);
	float transmitted = sqrt(1.0 - (1.0 - cosine * cosine) / (SEA_REFRACTIVE_INDEX * SEA_REFRACTIVE_INDEX));
	vec2 incident = vec2(cosine, SEA_REFRACTIVE_INDEX * cosine);
	vec2 refracted = vec2(SEA_REFRACTIVE_INDEX * transmitted, transmitted);
	vec2 polarized = (incident - refracted) / (incident + refracted);
	float dielectric = 0.5 * dot(polarized, polarized);
	float edge_weight = max(0.0, dielectric - SEA_NORMAL_INCIDENCE_REFLECTANCE) / (1.0 - SEA_NORMAL_INCIDENCE_REFLECTANCE);
	return mix(SEA_NORMAL_INCIDENCE_REFLECTANCE, grazing, mix(schlick, edge_weight, optical_blend));
}

vec3 sea_volume_source(SeaMedium medium, vec3 to_eye, vec3 sky_fill, float solar_visibility) {
	vec3 albedo = medium.scattering / (medium.absorption + medium.scattering);
	float phase = sea_forward_scatter(dot(-sea_scatter_to_sun, to_eye));
	vec3 sunlight = sea_scatter_irradiance.rgb * (SEA_SUN_SCATTER_GAIN * phase * solar_visibility);
	return albedo * (sky_fill * SEA_SKY_SCATTER_GAIN + sunlight);
}

vec3 sea_water_column_radiance(SeaMedium medium, vec3 source, vec3 bed, vec2 view_and_column_m, float solar_transmission) {
	float direct = clamp(solar_transmission, 0.0, 1.0) * smoothstep(0.0, SEA_MIN_SOLAR_ENTRY_COSINE, sea_scatter_to_sun.y);
	float entry_cosine = mix(SEA_DIFFUSE_ENTRY_COSINE, max(sea_scatter_to_sun.y, SEA_MIN_SOLAR_ENTRY_COSINE), direct);
	float light_path_m = view_and_column_m.y / entry_cosine;
	vec3 view_transmission = exp(-(medium.absorption + medium.scattering) * view_and_column_m.x);
	return bed * exp(-medium.absorption * light_path_m) * view_transmission
			+ source * (vec3(1.0) - view_transmission);
}

vec3 sea_subsurface_radiance(vec3 normal_ws, vec3 to_eye_ws, float height_in_sea_scales, float compression,
		vec2 aeration_foam, float calm, float solar_visibility, float storm, float sky_gain) {
	float crest = sea_thin_crest(height_in_sea_scales, compression);
	float foam_window = (1.0 - clamp(aeration_foam.y, 0.0, 1.0)) * (1.0 - calm);
	vec3 to_sun = normalize(sea_scatter_to_sun);
	float exit_cosine = clamp(dot(normal_ws, to_eye_ws), 0.0, 1.0);
	// A thin windward crest can transmit sunlight to the opposite face where diffuse reflection is weak.
	float wrapped_backlight = clamp((SEA_SCATTER_WRAP - dot(normal_ws, to_sun)) / (1.0 + SEA_SCATTER_WRAP), 0.0, 1.0);
	float towards_light = dot(-to_sun, to_eye_ws);
	float phase = sea_forward_scatter(towards_light);
	float pinch = smoothstep(SEA_CREST_COMPRESSION_RANGE.x, SEA_CREST_COMPRESSION_RANGE.y, compression);
	float thin_back = pinch * smoothstep(0.05, 0.72, towards_light);
	crest *= mix(1.0, thin_back, storm);
	vec3 sun = sea_scatter_irradiance.rgb * phase * (0.23 + 1.85 * wrapped_backlight);
	float sky_exposure = mix(SEA_TROUGH_CREST_SKY_EXPOSURE.x, SEA_TROUGH_CREST_SKY_EXPOSURE.y, crest);
	vec3 sky = (vec3(sea_scatter_irradiance.a) + aurora_ambient * 0.42) * (sky_gain * sky_exposure);
	float path_m = mix(SEA_TROUGH_CREST_PATH_M.x, SEA_TROUGH_CREST_PATH_M.y, crest);
	vec3 transmittance = exp(-SEA_EXTINCTION_PER_M * path_m * mix(1.28, 1.0, exit_cosine));
	vec3 clear_scatter = mix(SEA_CLEAR_SCATTER, SEA_STORM_CREST_SCATTER, storm * crest);
	vec3 scatter = mix(clear_scatter, SEA_AERATED_SCATTER, clamp(aeration_foam.x, 0.0, 1.0));
	return (sun * (crest * solar_visibility) + sky) * scatter * transmittance * sea_surface_transmission(exit_cosine) * foam_window;
}

vec3 sea_subsurface_radiance(vec3 normal_ws, vec3 to_eye_ws, float height_in_sea_scales, float compression,
		vec2 aeration_foam, float calm, float solar_visibility, float storm) {
	return sea_subsurface_radiance(normal_ws, to_eye_ws, height_in_sea_scales, compression, aeration_foam, calm, solar_visibility, storm, 1.0);
}

vec3 sea_subsurface_radiance(vec3 normal_ws, vec3 to_eye_ws, float height_in_sea_scales, float compression,
		vec2 aeration_foam, float calm, float solar_visibility) {
	return sea_subsurface_radiance(normal_ws, to_eye_ws, height_in_sea_scales, compression, aeration_foam, calm, solar_visibility, 0.0);
}

vec3 sea_subsurface_radiance(vec3 normal_ws, vec3 to_eye_ws, float height_in_sea_scales, float compression,
		vec2 aeration_foam, float calm) {
	return sea_subsurface_radiance(normal_ws, to_eye_ws, height_in_sea_scales, compression, aeration_foam, calm, 1.0);
}
