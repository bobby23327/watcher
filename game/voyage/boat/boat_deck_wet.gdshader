shader_type spatial;

#include "res://game/voyage/boat/boat_wet_surface.gdshaderinc"
#include "res://world/weather/launch_deck_flood.gdshaderinc"

uniform sampler2D timber : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec2 launch_deck_downhill;
varying vec3 deck_point;
const vec4 DECK_GUNWALE_HEIGHT = vec4(1.045, 0.855, 0.815, 0.865);

void vertex() {
	deck_point = VERTEX;
}

void fragment() {
	float roof = (1.0 - smoothstep(1.18, 1.37, abs(deck_point.z))) *
			(1.0 - smoothstep(1.01, 1.20, abs(deck_point.x)));
	float rain = launch_wet_weather.x * mix(0.92, 0.18, roof);
	float rail = launch_wet_height(DECK_GUNWALE_HEIGHT, deck_point.z);
	vec3 contact = vec3(deck_point.x, max(deck_point.y, rail), deck_point.z);
	float spray = launch_wet_weather.z * 0.65 * (1.0 - smoothstep(-3.31, -1.15, deck_point.z));
	float wet = max(rain, max(launch_wet_contact(contact), spray));
	vec2 film = vec2(0.0);
	if (launch_deck_domain.z > 0.0 && abs(deck_point.y - launch_deck_floor(deck_point.z, launch_deck_sheer(deck_point.z))) < 0.055) {
		film = launch_deck_water(deck_point.xz).gb;
	}
	float pooled = smoothstep(0.04, 0.78, film.x);
	wet = max(wet, film.y);
	vec3 wood = texture(timber, UV).rgb;
	ALBEDO = wood * mix(1.0, 0.64, wet) * mix(vec3(1.0), vec3(0.72, 0.85, 0.86), pooled);
	ROUGHNESS = mix(mix(0.90, 0.33, wet), 0.09, pooled);
	CLEARCOAT = 0.68 * pooled;
	CLEARCOAT_ROUGHNESS = 0.15;
	vec2 runoff = deck_point.xz - launch_deck_downhill * launch_wet_weather.y * 0.70;
	vec2 slope = vec2(sin(dot(runoff, vec2(38.0, 17.0))), sin(dot(runoff, vec2(-13.0, 31.0))));
	float resolved = 1.0 - smoothstep(0.035, 0.12, length(fwidth(deck_point.xz)));
	NORMAL = normalize(NORMAL + (TANGENT * slope.x + BINORMAL * slope.y) * (0.045 * pooled * resolved));
	METALLIC = 0.03;
}
