shader_type sky;
render_mode use_half_res_pass, use_quarter_res_pass;

#include "res://world/weather/maritime_sky.gdshaderinc"

uniform bool compositor_clouds = false;

void sky() {
	vec3 eye_km = POSITION * KM_PER_METRE;
	if (AT_QUARTER_RES_PASS) {
		COLOR = vec3(compositor_clouds && !AT_CUBEMAP_PASS ? 1.0 : 0.0);
	} else if (compositor_clouds && !AT_CUBEMAP_PASS) {
		// Native fog over black and white gives the compositor its scattering and transmission.
		COLOR = AT_HALF_RES_PASS ? vec3(0.0) : clear_sky(eye_km, EYEDIR, 1.0);
		ALPHA = AT_HALF_RES_PASS ? 0.0 : 1.0;
	} else if (AT_HALF_RES_PASS) {
		vec4 clouds = sky_cloud_layers(eye_km, EYEDIR, FRAGCOORD.xy);
		COLOR = clouds.rgb;
		ALPHA = clouds.a;
	} else {
		COLOR = HALF_RES_COLOR.rgb + clear_sky(eye_km, EYEDIR, 1.0) * (1.0 - HALF_RES_COLOR.a);
	}
}
