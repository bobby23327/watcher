shader_type spatial;

#include "res://game/voyage/boat/boat_wet_surface.gdshaderinc"

uniform sampler2D timber : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
varying vec3 deck_point;
const vec4 DECK_GUNWALE_HEIGHT = vec4(1.045, 0.855, 0.815, 0.865);

void vertex() {
	deck_point = VERTEX;
}

void fragment() {
	float roof = (1.0 - smoothstep(1.18, 1.37, abs(deck_point.z))) *
			(1.0 - smoothstep(0.83, 1.02, abs(deck_point.x)));
	float rain = launch_wet_weather.x * mix(0.92, 0.18, roof);
	float rail = launch_wet_height(DECK_GUNWALE_HEIGHT, deck_point.z);
	vec3 contact = vec3(deck_point.x, max(deck_point.y, rail), deck_point.z);
	float spray = launch_wet_weather.z * 0.65 * (1.0 - smoothstep(-3.31, -1.15, deck_point.z));
	float wet = max(rain, max(launch_wet_contact(contact), spray));
	vec3 wood = texture(timber, UV).rgb;
	ALBEDO = wood * mix(1.0, 0.64, wet);
	ROUGHNESS = mix(0.90, 0.33, wet);
	METALLIC = 0.03;
}
