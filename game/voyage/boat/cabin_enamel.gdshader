shader_type spatial;

#include "res://game/voyage/boat/boat_wet_surface.gdshaderinc"

uniform sampler2D paint : source_color, filter_linear_mipmap_anisotropic, repeat_enable;

void fragment() {
	vec3 pigment = texture(paint, UV).rgb;
	float wear = 1.0 - smoothstep(0.16, 0.40, pigment.g);
	float rain = launch_wet_weather.x;
	ALBEDO = mix(vec3(0.64, 0.60, 0.48), pigment, 0.20 + 0.35 * wear);
	ROUGHNESS = mix(0.49 + 0.20 * wear, 0.25, rain);
	METALLIC = 0.04;
	CLEARCOAT = 0.16 + 0.38 * rain;
	CLEARCOAT_ROUGHNESS = 0.24;
}
