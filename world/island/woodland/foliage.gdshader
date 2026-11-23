shader_type spatial;
render_mode cull_disabled, diffuse_burley;
#include "res://world/weather/environment_time.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "../materials/coastal_wind.gdshaderinc"

void vertex() {
	vec3 world_point = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float gust = 0.46 + 0.54 * coastal_gust(world_point, ENVIRONMENT_TIME);
	vec3 offset = vec3(wind_heading.x, -0.31, wind_heading.y) * (gust * UV2.x * wind_travel);
	VERTEX += inverse(mat3(MODEL_MATRIX)) * offset;
}

void fragment() {
	ALBEDO = COLOR.rgb;
	BACKLIGHT = COLOR.rgb * 0.18;
	ROUGHNESS = 0.91;
	rain_finish(rain_ground.x, clamp(UV2.x, 0.0, 1.0), 0.20, ALBEDO, ROUGHNESS);
}
