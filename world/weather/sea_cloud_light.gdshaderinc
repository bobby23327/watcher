#include "res://world/weather/solar_cloud_projection.gdshaderinc"
#include "res://world/weather/solar_surface_brdf.gdshaderinc"
#include "res://world/weather/cloud_wall_receiver.gdshaderinc"

// Forward+ allocates an interpolator slot per varying declaration, including fragment-to-light data.
#ifdef LOCAL_WATER_SCATTER
#include "res://world/weather/sea_facet_optics.gdshaderinc"
varying vec4 sea_light_transmission;
varying vec4 sea_column_light; // RGB holds lamp scattering, W holds the solar depth mask.
#define sea_open_face sea_light_transmission.z
#define sea_near_rim sea_light_transmission.w
#else
varying vec2 sea_light_transmission;
#endif
#define sea_sun_visibility sea_light_transmission.x
#define sea_wall_skylight sea_light_transmission.y

#ifdef AERATED_FOAM_LIGHT
const vec3 AERATED_CORE_ALBEDO = vec3(0.92, 0.96, 0.98);
const float BUBBLE_LIGHT_WRAP = 0.33;
const float MAX_FOAM_SUN_OCCLUSION = 0.32;
#ifdef LOCAL_WATER_SCATTER
varying vec3 sea_aerated_surface;
#define sea_foam_light sea_aerated_surface.xy
#define sea_glint_variance sea_aerated_surface.z
#else
varying vec2 sea_foam_light;
#endif

float aerated_diffuse(float cosine, float water_brdf, bool sun) {
	float wrap = max(cosine + BUBBLE_LIGHT_WRAP, 0.0) / (PI * pow(1.0 + BUBBLE_LIGHT_WRAP, 2.0));
	float occlusion = sun ? (1.0 - MAX_FOAM_SUN_OCCLUSION * sea_foam_light.y) : 1.0;
	return mix(water_brdf, wrap * occlusion, sea_foam_light.x);
}
#endif

float sea_cloud_transmission(vec3 surface) {
	return surface_directional_transmission(surface, sea_scatter_to_sun);
}

vec2 sea_cloud_transmission_and_rain(vec3 surface) {
	return surface_directional_transmission_and_rain(surface, sea_scatter_to_sun);
}

float sea_incident_solar_transmission(float solar_multiplier) {
	// Cloud compensation can exceed one when the island is darker than the water.
	return clamp(solar_multiplier * solar_cloud_reference_gain(sea_scatter_to_sun) * cloud_wall_light_carriers.x, 0.0, 1.0);
}

vec3 sea_water_radiance(SeaMedium medium, vec3 source, vec3 bed, vec2 view_and_column_m, float solar_multiplier) {
	return sea_water_column_radiance(medium, source, bed, view_and_column_m, sea_incident_solar_transmission(solar_multiplier));
}

#ifdef LOCAL_WATER_SCATTER
vec3 sea_face_scatter(vec4 cosines, bool sun) {
	float solar_column = sun ? sea_open_face * sea_column_light.w : 0.0;
	return sea_facet_scatter(cosines, solar_column, sea_near_rim);
}

vec3 sea_local_column_scatter(vec2 cosines, vec3 light_view, mat3 view_to_world) {
	// Lamp light scattered in the water column is independent of the surface foam's diffuse albedo.
	float transfer = sea_lamp_surface_transfer(cosines) * (1.0 - sea_foam_light.x);
	vec3 column = sea_column_light.rgb;
	#ifdef LAUNCH_WATER_LIGHTING
		column = launch_water_column_scatter(column, light_view, view_to_world);
	#endif
	return column * (transfer / PI);
}
#endif

void light() {
	if (LIGHT_IS_AREA) {
		DIFFUSE_LIGHT += ATTENUATION * LIGHT_COLOR * LIGHT_AREA_DIFFUSE_MULTIPLIER;
		SPECULAR_LIGHT += ATTENUATION * LIGHT_COLOR * LIGHT_AREA_SPECULAR_MULTIPLIER * SPECULAR_AMOUNT;
	} else if (ATTENUATION != 0.0) {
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
		vec4 cosines = vec4(nl, nv, nh, lh);
		#ifdef LOCAL_WATER_SCATTER
			SPECULAR_LIGHT += incident * sea_facet_reflection(cosines, ROUGHNESS, sea_glint_variance, f0, METALLIC, sea_open_face) * SPECULAR_AMOUNT;
			vec3 scatter = sea_face_scatter(cosines, sun);
			if (!LIGHT_IS_DIRECTIONAL) scatter += sea_local_column_scatter(cosines.xy, LIGHT, mat3(INV_VIEW_MATRIX));
			SPECULAR_LIGHT += incident * scatter;
		#else
		SPECULAR_LIGHT += incident * ggx_reflection(cosines, ROUGHNESS, f0, METALLIC) * SPECULAR_AMOUNT;
		#endif
	}
}
