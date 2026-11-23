shader_type spatial;
render_mode cull_disabled, diffuse_burley;
#include "../materials/coastal_wind.gdshaderinc"

void vertex() {
	vec3 world_point = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float gust = 0.46 + 0.54 * coastal_gust(world_point, TIME);
	vec3 offset = vec3(0.91, -0.31, -0.28) * (gust * UV2.x * wind_travel);
	VERTEX += inverse(mat3(MODEL_MATRIX)) * offset;
}

void fragment() {
	ALBEDO = COLOR.rgb;
	BACKLIGHT = COLOR.rgb * 0.18;
	ROUGHNESS = 0.91;
}
