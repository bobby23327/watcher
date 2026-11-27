#include "res://world/weather/foam_transport_domain.gdshaderinc"

uniform sampler2D foam_history : hint_default_transparent, repeat_disable, filter_linear;

uniform sampler2D foam_previous : hint_default_transparent, repeat_disable, filter_linear;
uniform float foam_history_blend = 0.0;

const vec2 FOAM_HISTORY_EDGE_UV = vec2(0.48, 0.50);

vec3 foam_history_at(vec2 sea_xz) {
	vec2 uv = foam_field_uv(sea_xz);
	vec2 edge = abs(uv - 0.5);
	float radius = max(edge.x, edge.y);
	if (radius >= FOAM_HISTORY_EDGE_UV.y) return vec3(0.0);
	float fade = 1.0 - smoothstep(FOAM_HISTORY_EDGE_UV.x, FOAM_HISTORY_EDGE_UV.y, radius);
	vec3 current = textureLod(foam_history, uv, 0.0).rgb;
	if (foam_history_blend >= 1.0) return current * fade;
	vec3 previous = textureLod(foam_previous, uv, 0.0).rgb;
	return mix(previous, current, foam_history_blend) * fade;
}

float retained_sand_at(vec2 p) {
	vec2 uv = foam_field_uv(p);
	if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return 0.0;
	float current = textureLod(foam_history, uv, 0.0).a;
	if (foam_history_blend >= 1.0) return current;
	float previous = textureLod(foam_previous, uv, 0.0).a;
	return mix(previous, current, foam_history_blend);
}
