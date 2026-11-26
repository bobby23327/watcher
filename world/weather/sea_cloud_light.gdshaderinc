#include "res://world/weather/solar_cloud_projection.gdshaderinc"
#include "res://world/weather/solar_surface_brdf.gdshaderinc"

varying float sea_sun_visibility;

const float SEA_SUN_GLINT_KNEE = 0.75;
const float SEA_SUN_GLINT_HEADROOM = 0.65;

vec3 sea_sun_glint(vec3 radiance) {
	// Keep grazing peaks in the HDR range where bloom can still reveal the wave contours.
	float peak = max(radiance.r, max(radiance.g, radiance.b));
	float excess = max(0.0, peak - SEA_SUN_GLINT_KNEE);
	float compressed = SEA_SUN_GLINT_KNEE + SEA_SUN_GLINT_HEADROOM * excess / (SEA_SUN_GLINT_HEADROOM + excess);
	return radiance * (compressed / max(peak, SEA_SUN_GLINT_KNEE));
}

#ifdef AERATED_FOAM_LIGHT
const vec3 AERATED_CORE_ALBEDO = vec3(0.92, 0.96, 0.98);
const float BUBBLE_LIGHT_WRAP = 0.33;
const float MAX_FOAM_SUN_OCCLUSION = 0.32;
varying vec2 sea_foam_light;

float aerated_diffuse(float cosine, float water_brdf, bool sun) {
	float wrap = max(cosine + BUBBLE_LIGHT_WRAP, 0.0) / (PI * pow(1.0 + BUBBLE_LIGHT_WRAP, 2.0));
	float occlusion = sun ? (1.0 - MAX_FOAM_SUN_OCCLUSION * sea_foam_light.y) : 1.0;
	return mix(water_brdf, wrap * occlusion, sea_foam_light.x);
}
#endif

float sea_cloud_transmission(vec3 surface) {
	return solar_cloud_transmission(surface, sea_scatter_to_sun);
}

vec3 sea_water_radiance(SeaMedium medium, vec3 source, vec3 bed, vec2 view_and_column_m, float solar_multiplier) {
	// Cloud compensation can exceed one when the island is darker than the water.
	float solar_transmission = solar_multiplier * solar_cloud_reference_gain(sea_scatter_to_sun);
	return sea_water_column_radiance(medium, source, bed, view_and_column_m, solar_transmission);
}

void light() {
	if (LIGHT_IS_AREA) {
		DIFFUSE_LIGHT += ATTENUATION * LIGHT_COLOR * LIGHT_AREA_DIFFUSE_MULTIPLIER;
		SPECULAR_LIGHT += ATTENUATION * LIGHT_COLOR * LIGHT_AREA_SPECULAR_MULTIPLIER * SPECULAR_AMOUNT;
	} else {
		float nl = max(dot(NORMAL, LIGHT), 0.0);
		bool sun = LIGHT_IS_DIRECTIONAL && dot(normalize(LIGHT), mat3(VIEW_MATRIX) * sea_scatter_to_sun) > SOLAR_DIRECTION_MATCH;
		vec3 incident = LIGHT_COLOR * (ATTENUATION * (sun ? sea_sun_visibility : 1.0));
		vec3 half_direction = (LIGHT + VIEW) / max(length(LIGHT + VIEW), 1e-5);
		float nv = max(dot(NORMAL, VIEW), 0.0001), nh = clamp(dot(NORMAL, half_direction), 0.0, 1.0);
		float lh = clamp(dot(LIGHT, half_direction), 0.0, 1.0);
		vec3 f0 = mix(vec3(SEA_NORMAL_INCIDENCE_REFLECTANCE), ALBEDO, METALLIC);
		float diffuse = burley_diffuse(nl, nv, lh, ROUGHNESS);
		#ifdef AERATED_FOAM_LIGHT
			diffuse = aerated_diffuse(dot(NORMAL, LIGHT), diffuse, sun);
		#endif
		DIFFUSE_LIGHT += incident * diffuse;
		vec3 specular = incident * ggx_reflection(vec4(nl, nv, nh, lh), ROUGHNESS, f0, METALLIC) * SPECULAR_AMOUNT;
		SPECULAR_LIGHT += sun ? sea_sun_glint(specular) : specular;
	}
}
