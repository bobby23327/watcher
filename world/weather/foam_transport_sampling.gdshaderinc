#include "res://world/weather/foam_transport_domain.gdshaderinc"

uniform sampler2D foam_history : hint_default_black, repeat_disable, filter_linear;

uniform sampler2D foam_previous : hint_default_black, repeat_disable, filter_linear;
uniform float foam_history_blend = 0.0;

vec3 foam_history_at(vec2 world_xz) {
	vec2 uv = foam_field_uv(world_xz);
	vec2 edge = abs(uv - 0.5);
	float fade = 1.0 - smoothstep(0.48, 0.50, max(edge.x, edge.y));
	vec3 previous = texture(foam_previous, uv).rgb;
	return mix(previous, texture(foam_history, uv).rgb, foam_history_blend) * fade;
}

vec2 transported_foam(vec2 world_xz) {
	return foam_history_at(world_xz).rg;
}
