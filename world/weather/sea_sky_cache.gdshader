shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/maritime_sky.gdshaderinc"

uniform vec3 observer_km;

void fragment() {
	// A hemi-octahedral map puts the zenith at the centre and the whole horizon on the border.
	vec2 square = 2.0 * UV - 1.0;
	vec2 xz = 0.5 * vec2(square.x + square.y, square.x - square.y);
	vec3 ray = normalize(vec3(xz.x, 1.0 - abs(xz.x) - abs(xz.y), xz.y));
	vec4 clouds = sky_cloud_layers(observer_km, ray, FRAGCOORD.xy);
	// The water's direct-light BRDF already evaluates the sun and moon highlights.
	COLOR = vec4(clouds.rgb + (1.0 - clouds.a) * clear_sky(observer_km, ray, 0.0), 1.0);
}
