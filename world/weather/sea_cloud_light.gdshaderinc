#include "res://world/weather/solar_cloud_projection.gdshaderinc"
#include "res://world/weather/solar_surface_brdf.gdshaderinc"

varying float sea_sun_visibility;

float sea_cloud_transmission(vec3 surface) {
	return solar_cloud_transmission(surface, sea_scatter_to_sun);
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
		DIFFUSE_LIGHT += incident * burley_diffuse(nl, nv, lh, ROUGHNESS);
		SPECULAR_LIGHT += incident * ggx_reflection(vec4(nl, nv, nh, lh), ROUGHNESS, f0, METALLIC) * SPECULAR_AMOUNT;
	}
}
