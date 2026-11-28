#include "res://world/materials/painted_form.gdshaderinc"
#include "res://world/weather/solar_surface_brdf.gdshaderinc"

// This path replaces only the default Burley / GGX light. Authored light processors
// and native clearcoat, anisotropy, subsurface or transmission keep their own response.
void light() {
	vec3 mp_incident = LIGHT_COLOR * ATTENUATION;
	if (LIGHT_IS_AREA) {
		DIFFUSE_LIGHT += mp_incident * LIGHT_AREA_DIFFUSE_MULTIPLIER;
		SPECULAR_LIGHT += mp_incident * SPECULAR_AMOUNT * LIGHT_AREA_SPECULAR_MULTIPLIER;
	} else {
		vec3 mp_h = (VIEW + LIGHT) / max(length(VIEW + LIGHT), 0.00001);
		float mp_nl = clamp(dot(NORMAL, LIGHT), 0.0, 1.0);
		float mp_nv = clamp(dot(NORMAL, VIEW), 0.0001, 1.0);
		float mp_nh = clamp(dot(NORMAL, mp_h), 0.0, 1.0);
		float mp_lh = clamp(dot(LIGHT, mp_h), 0.0, 1.0);
		vec3 mp_f0 = mix(vec3(0.16 * mp_surface_specular * mp_surface_specular), ALBEDO, METALLIC);
		DIFFUSE_LIGHT += mp_incident * burley_diffuse(mp_nl, mp_nv, mp_lh, ROUGHNESS) *
				painted_diffuse_tint(mp_nl, mp_diffuse_weight);
		SPECULAR_LIGHT += mp_incident * SPECULAR_AMOUNT *
				ggx_reflection(vec4(mp_nl, mp_nv, mp_nh, mp_lh), ROUGHNESS, mp_f0, METALLIC);
	}
}
