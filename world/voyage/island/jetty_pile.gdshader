shader_type spatial;
#include "res://world/ecology/structure_age.gdshaderinc"

uniform sampler2D tarred_wood : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
varying vec3 timber_position;
varying float cut_face;

void vertex() {
	timber_position = VERTEX;
	cut_face = smoothstep(0.81, 0.97, NORMAL.y);
}

vec3 head_grain(vec2 cut, float seed) {
	vec2 offset = cut - 0.24 * vec2(sin(seed), cos(seed * 2.1));
	float angle = atan(offset.y, offset.x);
	float radius = length(offset) * (1.0 + 0.036 * sin(angle * 3.0 + seed));
	float growth = radius * 84.0 + 1.2 * sin(radius * 13.0 - angle);
	float ring = (0.5 + 0.5 * cos(growth)) * (1.0 - smoothstep(0.75, 3.0, fwidth(growth)));
	float split = abs(sin(angle * 2.0 + seed + radius * 0.11)) * radius;
	float checks = (1.0 - smoothstep(0.012, 0.034, split)) * smoothstep(0.16, 0.83, radius);
	return mix(vec3(0.26, 0.196, 0.135), vec3(0.32, 0.299, 0.255), radius * 0.71)
		* (1.0 - ring * 0.26 - checks * 0.79);
}

void fragment() {
	vec2 wrap = vec2(UV.x * 0.82, UV.y * 0.47);
	vec3 tar = texture(tarred_wood, wrap).rgb;
	float fibre = texture(tarred_wood, wrap * vec2(2.1, 0.81)).r;
	float tide = 1.0 - smoothstep(-0.12, 0.23, timber_position.y - 1.4 * fibre);
	vec3 timber = mix(vec3(0.088, 0.070, 0.050) + tar * 0.8, vec3(0.041, 0.050, 0.034) + tar * 0.28, tide);
	float seed = timber_position.z * 0.18 + sign(timber_position.x) * 2.7;
	ALBEDO = mix(timber, head_grain(UV,seed), cut_face);
	ROUGHNESS = mix(0.84 - 0.38 * tide, 0.92, cut_face);
	scale_at_draft(timber_position.y, clamp(fibre * 3.5, 0.0, 1.0), ALBEDO, ROUGHNESS);
}
