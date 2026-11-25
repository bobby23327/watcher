#include "res://world/weather/foam_transport_domain.gdshaderinc"

uniform sampler2D foam_history : hint_default_black, repeat_disable, filter_linear;

uniform sampler2D foam_previous : hint_default_black, repeat_disable, filter_linear;
uniform float foam_history_blend = 0.0;

vec2 transported_foam(vec2 world_xz) {
	vec2 uv = foam_field_uv(world_xz);
	vec2 edge = abs(uv - 0.5);
	float fade = 1.0 - smoothstep(0.48, 0.50, max(edge.x, edge.y));
	vec2 previous = texture(foam_previous, uv).rg;
	return mix(previous, texture(foam_history, uv).rg, foam_history_blend) * fade;
}
