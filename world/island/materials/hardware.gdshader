shader_type spatial;
#include "res://world/weather/environment_time.gdshaderinc"
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "coastal_wind.gdshaderinc"
#include "chain_span.gdshaderinc"
varying vec3 point;
void vertex() {
	point = VERTEX;
	if (chain_enabled) pose_chain(INSTANCE_CUSTOM, VERTEX, NORMAL);
	rain_face = normalize(MODEL_NORMAL_MATRIX * NORMAL);
	if (wind_travel > 0.0 && UV2.x > 0.0) {
		vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
		float sway = coastal_gust(world, ENVIRONMENT_TIME);
		vec3 shift = vec3(wind_heading.x * sway, 0.09 * sway * sway, wind_heading.y * sway);
		VERTEX += inverse(mat3(MODEL_MATRIX)) * shift * (UV2.x * wind_travel);
	}
}
void fragment() {
	float fleck = fract(sin(dot(floor(point * 26.0), vec3(23.31, 18.27, 9.59))) * 4375.48);
	vec3 colour = chain_enabled && chain_tube ? vec3(0.092, 0.086, 0.072) : COLOR.rgb;
	float rubber = 1.0 - smoothstep(0.041, 0.08, colour.r);
	ALBEDO = colour * (0.77 + fleck * 0.23);
	METALLIC = mix(0.64, 0.11, rubber);
	ROUGHNESS = mix(0.54, 0.32, rubber) + fleck * 0.07;
	rain_finish(surface_moisture(rain_face), fleck, mix(0.10, 0.22, rubber), ALBEDO, ROUGHNESS);
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
}
