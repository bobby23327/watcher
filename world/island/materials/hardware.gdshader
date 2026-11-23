shader_type spatial;
#include "coastal_wind.gdshaderinc"
varying vec3 point;
void vertex() {
	point = VERTEX;
	if (wind_travel > 0.0 && UV2.x > 0.0) {
		vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
		float sway = coastal_gust(world, TIME);
		vec3 shift = vec3(sway * 0.91, 0.09 * sway * sway, -sway * 0.39);
		VERTEX += inverse(mat3(MODEL_MATRIX)) * shift * (UV2.x * wind_travel);
	}
}
void fragment() {
	float fleck = fract(sin(dot(floor(point * 26.0), vec3(23.31, 18.27, 9.59))) * 4375.48);
	float rubber = 1.0 - smoothstep(0.041, 0.08, COLOR.r);
	ALBEDO = COLOR.rgb * (0.77 + fleck * 0.23);
	METALLIC = mix(0.64, 0.11, rubber);
	ROUGHNESS = mix(0.54, 0.32, rubber) + fleck * 0.07;
}
