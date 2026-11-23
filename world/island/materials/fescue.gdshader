shader_type spatial;
render_mode cull_disabled, diffuse_burley;
#include "res://world/weather/environment_time.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "coastal_wind.gdshaderinc"

void vertex() {
	if (wind_travel > 0.0 && UV2.x > 0.0) {
		vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
		float bend = 0.54 + 0.46 * coastal_gust(world, ENVIRONMENT_TIME);
		vec3 lean = vec3(wind_heading.x, -0.38, wind_heading.y) * (bend * UV2.x * wind_travel);
		VERTEX += inverse(mat3(MODEL_MATRIX)) * lean;
	}
}

void fragment() {
	ALBEDO = COLOR.rgb;
	ROUGHNESS = 0.92;
	rain_finish(rain_ground.x, clamp(UV2.x, 0.0, 1.0), 0.20, ALBEDO, ROUGHNESS);
}
