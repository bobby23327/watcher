shader_type spatial;
render_mode cull_disabled, diffuse_burley;
#include "coastal_wind.gdshaderinc"

void vertex() {
	if (wind_travel > 0.0 && UV2.x > 0.0) {
		vec3 world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
		float bend = 0.54 + 0.46 * coastal_gust(world, TIME);
		vec3 lean = vec3(0.84, -0.38, -0.32) * (bend * UV2.x * wind_travel);
		VERTEX += inverse(mat3(MODEL_MATRIX)) * lean;
	}
}

void fragment() {
	ALBEDO = COLOR.rgb;
	ROUGHNESS = 0.92;
}
