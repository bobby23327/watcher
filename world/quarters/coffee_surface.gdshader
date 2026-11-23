shader_type spatial;
#include "res://world/weather/environment_time.gdshaderinc"

uniform bool resonating = false;
uniform vec4 roast : source_color = vec4(0.105, 0.063, 0.04, 1.0);
uniform float wave_count : hint_range(2.0, 18.0) = 9.0;
uniform float wave_speed : hint_range(0.1, 6.0) = 2.7;

void fragment() {
	vec2 point = (UV - vec2(0.5)) * 2.0;
	float radius = length(point);
	if (radius > 1.0) {
		discard;
	}
	float slope = 0.0;
	if (resonating) {
		float falloff = smoothstep(0.03, 0.2, radius) * (1.0 - smoothstep(0.82, 1.0, radius));
		slope = cos(radius * TAU * wave_count - ENVIRONMENT_TIME * wave_speed) * falloff;
	}
	vec2 gradient = point / max(radius, 0.001) * slope * 0.29;
	NORMAL_MAP = normalize(vec3(gradient, 1.0)) * 0.5 + 0.5;
	ALBEDO = roast.rgb * (1.0 + 0.36 * slope);
	ROUGHNESS = 0.18;
	SPECULAR = 0.82;
}
