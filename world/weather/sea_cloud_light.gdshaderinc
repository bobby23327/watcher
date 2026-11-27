#include "res://world/weather/solar_cloud_projection.gdshaderinc"
#include "res://world/weather/solar_surface_brdf.gdshaderinc"
#include "res://world/weather/cloud_wall_receiver.gdshaderinc"

// Forward+ allocates an interpolator slot per varying declaration, including fragment-to-light data.
varying vec2 sea_light_transmission;
#define sea_sun_visibility sea_light_transmission.x
#define sea_wall_skylight sea_light_transmission.y
#ifdef LOCAL_WATER_SCATTER
varying float sea_lamp_column;
#endif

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
	return surface_directional_transmission(surface, sea_scatter_to_sun);
}

vec3 sea_water_radiance(SeaMedium medium, vec3 source, vec3 bed, vec2 view_and_column_m, float solar_multiplier) {
	// Cloud compensation can exceed one when the island is darker than the water.
	float solar_transmission = solar_multiplier * (solar_cloud_reference_gain(sea_scatter_to_sun) * cloud_wall_light_carriers.x);
	return sea_water_column_radiance(medium, source, bed, view_and_column_m, solar_transmission);
}

void light() {
	if (LIGHT_IS_AREA) {
		DIFFUSE_LIGHT += ATTENUATION * LIGHT_COLOR * LIGHT_AREA_DIFFUSE_MULTIPLIER;
		SPECULAR_LIGHT += ATTENUATION * LIGHT_COLOR * LIGHT_AREA_SPECULAR_MULTIPLIER * SPECULAR_AMOUNT;
	} else {
		float nl = max(dot(NORMAL, LIGHT), 0.0);
		bool sun = LIGHT_IS_DIRECTIONAL && surface_celestial_light(LIGHT, mat3(VIEW_MATRIX), sea_scatter_to_sun);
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
		SPECULAR_LIGHT += incident * ggx_reflection(vec4(nl, nv, nh, lh), ROUGHNESS, f0, METALLIC) * SPECULAR_AMOUNT;
		#ifdef LOCAL_WATER_SCATTER
		if (!LIGHT_IS_DIRECTIONAL) {
			// Water-column radiance is independent of the foam albedo that multiplies DIFFUSE_LIGHT.
			float through_surface = sea_surface_transmission(nl) * sea_surface_transmission(nv);
			SPECULAR_LIGHT += incident * SEA_CLEAR_SCATTER * (nl * through_surface / PI)
					* sea_lamp_column * (1.0 - sea_foam_light.x);
		}
		#endif
	}
}
