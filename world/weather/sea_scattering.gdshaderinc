uniform vec3 sea_scatter_to_sun = vec3(-0.855, 0.362, -0.371);
uniform vec4 sea_scatter_irradiance = vec4(1.27, 0.704, 0.375, 0.70);

const vec3 SEA_EXTINCTION_PER_M = vec3(0.73, 0.27, 0.19);
const vec3 SEA_CLEAR_SCATTER = vec3(0.047, 0.238, 0.194);
const vec3 SEA_AERATED_SCATTER = vec3(0.19, 0.37, 0.33);
const vec3 SEA_STORM_CREST_SCATTER = vec3(0.056, 0.44, 0.24);
const vec2 SEA_CREST_HEIGHT_RANGE = vec2(-0.12, 1.08);
const vec2 SEA_CREST_COMPRESSION_RANGE = vec2(0.015, 0.21);
const vec2 SEA_TROUGH_CREST_PATH_M = vec2(9.0, 0.72);
const vec2 SEA_TROUGH_CREST_SKY_EXPOSURE = vec2(0.035, 0.24);
const float SEA_PHASE_ANISOTROPY = 0.53;
const float SEA_SCATTER_WRAP = 0.72;
const float SEA_NORMAL_INCIDENCE_REFLECTANCE = 0.0204;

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

vec3 sea_subsurface_radiance(vec3 normal_ws, vec3 to_eye_ws, float height_in_sea_scales, float compression,
		vec2 aeration_foam, float calm, float solar_visibility, float storm) {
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
	float sky = sea_scatter_irradiance.a * mix(SEA_TROUGH_CREST_SKY_EXPOSURE.x, SEA_TROUGH_CREST_SKY_EXPOSURE.y, crest);
	float path_m = mix(SEA_TROUGH_CREST_PATH_M.x, SEA_TROUGH_CREST_PATH_M.y, crest);
	vec3 transmittance = exp(-SEA_EXTINCTION_PER_M * path_m * mix(1.28, 1.0, exit_cosine));
	vec3 clear_scatter = mix(SEA_CLEAR_SCATTER, SEA_STORM_CREST_SCATTER, storm * crest);
	vec3 scatter = mix(clear_scatter, SEA_AERATED_SCATTER, clamp(aeration_foam.x, 0.0, 1.0));
	return (sun * (crest * solar_visibility) + vec3(sky)) * scatter * transmittance * sea_surface_transmission(exit_cosine) * foam_window;
}

vec3 sea_subsurface_radiance(vec3 normal_ws, vec3 to_eye_ws, float height_in_sea_scales, float compression,
		vec2 aeration_foam, float calm, float solar_visibility) {
	return sea_subsurface_radiance(normal_ws, to_eye_ws, height_in_sea_scales, compression, aeration_foam, calm, solar_visibility, 0.0);
}

vec3 sea_subsurface_radiance(vec3 normal_ws, vec3 to_eye_ws, float height_in_sea_scales, float compression,
		vec2 aeration_foam, float calm) {
	return sea_subsurface_radiance(normal_ws, to_eye_ws, height_in_sea_scales, compression, aeration_foam, calm, 1.0);
}
