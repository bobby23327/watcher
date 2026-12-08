uniform sampler2D offshore_foam_history : hint_default_black, repeat_disable, filter_linear;
uniform vec4 offshore_foam_domain = vec4(0.0); // Coast-space center, inverse width, active.
uniform sampler2D offshore_foam_near_history : hint_default_black, repeat_disable, filter_linear;
uniform vec4 offshore_foam_near_domain = vec4(0.0);
uniform sampler2D offshore_contact_history : hint_default_black, repeat_disable, filter_linear;
uniform bool offshore_contact_active = false;
uniform sampler2D offshore_foam_band_history : hint_default_transparent, repeat_disable, filter_linear;

#include "res://world/weather/offshore_foam_band_response.gdshaderinc"

const vec2 NEAR_FILM_EDGE_UV = vec2(0.35, 0.49);
const float INDIVIDUAL_BAND_FILM_GAIN = 0.36;

vec3 offshore_level_film(sampler2D field, vec2 uv, bool fine) {
	vec2 wave = textureLod(field, uv, 0.0).ra;
	float contact = 0.0;
	if (offshore_contact_active) {
		vec2 volumes = textureLod(offshore_contact_history, uv, 0.0).rg;
		contact = fine ? volumes.r : volumes.g;
	}
	return vec3(wave, contact);
}

vec3 offshore_fine_film(vec2 uv, vec2 parcel) {
	vec3 foam = offshore_level_film(offshore_foam_near_history, uv, true);
	vec2 offset = (parcel - offshore_foam_near_domain.xy) * offshore_foam_near_domain.z;
	float edge = max(abs(offset.x), abs(offset.y));
	if (edge < 0.5 && foam.x != 1.0) {
		float cover = offshore_band_union(textureLod(offshore_foam_band_history, offset + 0.5, 0.0));
		foam.x += (1.0 - foam.x) * INDIVIDUAL_BAND_FILM_GAIN * cover * (1.0 - smoothstep(0.45, 0.50, edge));
	}
	return foam;
}

vec3 offshore_history_layers(vec2 p, vec2 parcel, vec2 far_uv) {
	vec2 point = (p - offshore_foam_near_domain.xy) * offshore_foam_near_domain.z;
	if (offshore_foam_domain.w <= 0.0) return offshore_fine_film(point + 0.5, parcel);
	float edge = max(abs(point.x), abs(point.y));
	float detail = offshore_foam_near_domain.w * (1.0 - smoothstep(NEAR_FILM_EDGE_UV.x, NEAR_FILM_EDGE_UV.y, edge));
	if (detail >= 1.0) return offshore_fine_film(point + 0.5, parcel);
	vec3 outer = offshore_level_film(offshore_foam_history, far_uv, false);
	if (detail <= 0.0) return outer;
	return mix(outer, offshore_fine_film(point + 0.5, parcel), detail);
}
