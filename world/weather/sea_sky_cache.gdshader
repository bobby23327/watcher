shader_type canvas_item;
render_mode unshaded, blend_disabled;

#include "res://world/weather/maritime_sky.gdshaderinc"
#include "res://world/weather/sea_sky_direction.gdshaderinc"

uniform vec3 observer_km;
uniform float cache_side = 96.0;

void fragment() {
	// A hemi-octahedral map puts the zenith at the centre and the whole horizon on the border.
	vec3 ray = sea_sky_direction(FRAGCOORD.xy / cache_side);
	vec4 clouds = sky_cloud_layers(observer_km, ray, FRAGCOORD.xy);
	// The water's direct-light BRDF already evaluates the sun and moon highlights.
	vec3 backdrop = clear_sky(observer_km, ray, 0.0) + aurora_backdrop(observer_km, ray);
	COLOR = vec4(clouds.rgb + (1.0 - clouds.a) * backdrop, 1.0);
}
