shader_type spatial;
#define LAND_CLEARCOAT
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://game/voyage/boat/launch_brush.gdshaderinc"

#include "res://game/voyage/boat/boat_wet_surface.gdshaderinc"
#include "res://world/weather/launch_deck_flood.gdshaderinc"

uniform sampler2D timber : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform vec2 launch_deck_downhill;
const vec4 DECK_GUNWALE_HEIGHT = vec4(1.045, 0.855, 0.815, 0.865);

vec2 deck_finish_state(vec3 point) {
	float roof = (1.0 - smoothstep(1.18, 1.37, abs(point.z))) *
			(1.0 - smoothstep(1.01, 1.20, abs(point.x)));
	float rain = launch_wet_weather.x * mix(0.92, 0.18, roof);
	float rail = launch_wet_height(DECK_GUNWALE_HEIGHT, point.z);
	vec3 contact = vec3(point.x, max(point.y, rail), point.z);
	float spray = launch_wet_weather.z * 0.65 * (1.0 - smoothstep(-3.31, -1.15, point.z));
	float wet = max(rain, max(launch_wet_contact(contact), spray));
	vec2 film = vec2(0.0);
	if (launch_deck_domain.z > 0.0 && abs(point.y - launch_deck_floor(point.z, launch_deck_sheer(point.z))) < 0.055) {
		film = launch_deck_water(point.xz).gb;
	}
	float pooled = smoothstep(0.04, 0.78, film.x);
	wet = max(wet, film.y);
	return vec2(wet, pooled);
}

void fragment() {
	vec2 state = deck_finish_state(launch_point);
	float wet = state.x, pooled = state.y;
	PaintSample stroke = launch_strokes(1.32);
	vec3 wood = texture(timber, UV).rgb;
	wood = laid_pigment(wood, stroke, mix(0.96, 0.52, wet));
	NORMAL = bristle_normal(NORMAL, VIEW_MATRIX * MODEL_MATRIX, stroke, 0.68 * (1.0 - pooled));
	ALBEDO = wood * mix(1.0, 0.64, wet) * mix(vec3(1.0), vec3(0.72, 0.85, 0.86), pooled);
	ROUGHNESS = mix(mix(0.90, 0.33, wet), 0.09, pooled);
	CLEARCOAT = 0.68 * pooled;
	CLEARCOAT_ROUGHNESS = 0.15;
	vec2 runoff = launch_point.xz - launch_deck_downhill * launch_wet_weather.y * 0.70;
	vec2 slope = vec2(sin(dot(runoff, vec2(38.0, 17.0))), sin(dot(runoff, vec2(-13.0, 31.0))));
	float resolved = 1.0 - smoothstep(0.035, 0.12, length(fwidth(launch_point.xz)));
	NORMAL = normalize(NORMAL + (TANGENT * slope.x + BINORMAL * slope.y) * (0.045 * pooled * resolved));
	METALLIC = 0.03;
	SPECULAR = 0.50;
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	painted_form_strength = mix(0.84, 0.36, pooled);
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
	land_coat = vec2(CLEARCOAT, CLEARCOAT_ROUGHNESS);
}
