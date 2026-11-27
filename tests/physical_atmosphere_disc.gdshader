shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/horizon_light.gdshaderinc"

void fragment() {
	const float disc_radius = 0.00465;
	const vec2 test_altitudes = vec2(-0.012, 0.014);
	float elevation = mix(test_altitudes.x, test_altitudes.y, UV.x);
	vec3 ray = vec3(0.0, sin(elevation), cos(elevation));
	float distance_to_disc = apparent_sun_angle(ray, disc_radius);
	COLOR = vec4(vec3(float(distance_to_disc <= disc_radius)), 1.0);
}
