shader_type sky;
render_mode use_half_res_pass;

#include "res://world/weather/maritime_sky.gdshaderinc"

void sky() {
	vec3 eye_km = POSITION * KM_PER_METRE;
	if (AT_HALF_RES_PASS) {
		vec4 clouds = sky_cloud_layers(eye_km, EYEDIR, FRAGCOORD.xy);
		COLOR = clouds.rgb;
		ALPHA = clouds.a;
	} else {
		COLOR = HALF_RES_COLOR.rgb + clear_sky(eye_km, EYEDIR, 1.0) * (1.0 - HALF_RES_COLOR.a);
	}
}
