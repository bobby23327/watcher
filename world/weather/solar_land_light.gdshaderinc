#include "res://world/weather/solar_cloud_projection.gdshaderinc"
#include "res://world/weather/solar_surface_brdf.gdshaderinc"
#include "res://world/weather/cloud_wall_receiver.gdshaderinc"
#include "res://world/weather/sky_diffuse_irradiance.gdshaderinc"

uniform vec3 solar_direction = vec3(0.0, 1.0, 0.0);
uniform vec3 cloud_wall_open_fill = vec3(0.0);
varying float land_sun_visibility;
varying float land_specular;
#ifdef PAINTED_FORM_LIGHT
#include "res://world/materials/painted_form.gdshaderinc"
varying float painted_form_strength;
#endif

vec4 land_sky_fill(vec3 normal_view, mat4 world_from_view, vec3 position_m, float clear_weight) {
	float formation = cloud_wall_front.w;
	if (formation <= 0.0 && clear_weight <= 0.0) { return vec4(0.0); }
	vec3 fill = cloud_wall_open_fill;
#ifdef PAINTED_FORM_LIGHT
	// Give these surfaces more of the measured hemisphere during daylight.
	clear_weight += (1.0 - clear_weight) * clear_weight * painted_form_strength * smoothstep(-0.12, 0.08, solar_direction.y);
#endif
	float weight = mix(clear_weight, 1.0, formation);
	if (sky_diffuse_strength > 0.0) {
		vec3 light = sky_diffuse_irradiance(normalize(mat3(world_from_view) * normal_view));
#ifdef PAINTED_FORM_LIGHT
		light = painted_sky_pigment(light, solar_direction.y, painted_form_strength);
#endif
		if (formation <= 0.0) { return vec4(light, clear_weight); }
		fill = mix(fill, light, sky_diffuse_strength);
		if (formation < 1.0) { fill = mix(light, fill, formation / weight); }
	}
	return vec4(fill * wall_sky_transmission(position_m.xz * 0.001), weight);
}

vec4 land_sky_fill(vec3 normal_view, mat4 world_from_view, vec3 position_m) {
	return land_sky_fill(normal_view, world_from_view, position_m, sky_diffuse_strength);
}
#ifdef LAND_CLEARCOAT
varying vec2 land_coat;

float coat_reflection(float nl, float nh, float lh, float fresnel) {
	float distribution = ggx_distribution(nh, mix(0.001, 0.1, land_coat.y));
	return distribution * fresnel * nl * 0.25 / (lh * lh + 0.0001);
}
#endif
#ifdef LAND_RIM
varying vec2 land_rim;
#endif

void light() {
	if (LIGHT_IS_AREA) {
		DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * LIGHT_AREA_DIFFUSE_MULTIPLIER;
		SPECULAR_LIGHT += LIGHT_COLOR * ATTENUATION * LIGHT_AREA_SPECULAR_MULTIPLIER * SPECULAR_AMOUNT;
	} else {
		bool sun = LIGHT_IS_DIRECTIONAL && surface_celestial_light(LIGHT, mat3(VIEW_MATRIX), solar_direction);
		vec3 source = LIGHT_COLOR * (sun ? land_sun_visibility : 1.0);
		vec3 incident = source * ATTENUATION;
		vec3 half_direction = (LIGHT + VIEW) / max(length(LIGHT + VIEW), 1e-5);
		float nl = max(dot(NORMAL, LIGHT), 0.0), nv = max(dot(NORMAL, VIEW), 0.0001);
		float nh = clamp(dot(NORMAL, half_direction), 0.0, 1.0), lh = clamp(dot(LIGHT, half_direction), 0.0, 1.0);
		float diffuse = burley_diffuse(nl, nv, lh, ROUGHNESS);
		vec3 f0 = mix(vec3(0.16 * land_specular * land_specular), ALBEDO, METALLIC);
		float base = 1.0;
#ifdef LAND_CLEARCOAT
		float fresnel = land_coat.x * mix(0.04, 1.0, schlick_weight(lh));
		base -= fresnel;
		vec3 coated_f0 = clamp(f0 * (f0 * (0.941892 - 0.263008 * f0) + 0.346479) - 0.0285998, 0.0, 1.0);
		f0 = mix(f0, coated_f0, land_coat.x);
		SPECULAR_LIGHT += incident * SPECULAR_AMOUNT * coat_reflection(nl, nh, lh, fresnel);
		DIFFUSE_LIGHT += incident * BACKLIGHT * (1.0 / PI - diffuse);
#endif
#ifdef LAND_RIM
		float rim = pow(max(0.0001, 1.0 - nv), max(0.0, (1.0 - ROUGHNESS) * 16.0));
#ifdef PAINTED_FORM_LIGHT
		rim *= ATTENUATION;
#endif
		DIFFUSE_LIGHT += source * rim * land_rim.x * mix(vec3(1.0), ALBEDO, land_rim.y);
#endif
		vec3 diffuse_light = incident * base * diffuse;
#ifdef PAINTED_FORM_LIGHT
		diffuse_light *= painted_diffuse_tint(nl, painted_form_strength);
#endif
		DIFFUSE_LIGHT += diffuse_light;
		SPECULAR_LIGHT += incident * base * SPECULAR_AMOUNT * ggx_reflection(vec4(nl, nv, nh, lh), ROUGHNESS, f0, METALLIC);
	}
}
