shader_type spatial;
render_mode cull_disabled, diffuse_burley;
#include "res://world/weather/environment_time.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "../materials/coastal_wind.gdshaderinc"

#include "blade_surface.gdshaderinc"

void vertex() {
	vec3 world_point = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float gust = 0.46 + 0.54 * coastal_gust(world_point, ENVIRONMENT_TIME - 0.12 * UV2.x);
	vec3 offset = vec3(wind_heading.x, -0.31, wind_heading.y) * (gust * UV2.x * wind_travel);
	VERTEX += inverse(mat3(MODEL_MATRIX)) * offset;
}

void fragment() {
	ALBEDO = clamp(COLOR.rgb, vec3(0.0), vec3(1.0));
	float thinness = 0.12;
	ROUGHNESS = 0.91;
	// Stems, seed heads and petals use their own vertex pigments; only leaves have a blade UV.
	if (UV.x >= 0.0) { shade_blade(UV, ALBEDO, ROUGHNESS, thinness); }
	BACKLIGHT = ALBEDO * thinness;
	rain_finish(rain_ground.x, clamp(UV2.x, 0.0, 1.0), 0.20, ALBEDO, ROUGHNESS);
}
