shader_type spatial;
render_mode cull_disabled, diffuse_burley;
#include "res://world/weather/environment_time.gdshaderinc"
#include "res://world/weather/rain_surfaces/rain_surface.gdshaderinc"
#include "coastal_wind.gdshaderinc"
#include "../woodland/blade_surface.gdshaderinc"
uniform sampler2D crust_detail : filter_linear_mipmap_anisotropic, repeat_enable;
varying vec2 cap_position;

void vertex() {
	cap_position = VERTEX.xz;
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
	float thinness = 0.0;
	if (UV.x >= 0.0 && UV.x <= 1.0 && UV.y > 0.0) { shade_blade(UV, ALBEDO, ROUGHNESS, thinness); }
	if (UV.x >= 2.0) {
		vec3 crust = texture(crust_detail, cap_position * 1.85).rgb;
		float lip = smoothstep(2.62, 3.0, UV.x);
		ALBEDO = mix(vec3(0.069, 0.083, 0.052), vec3(0.23, 0.25, 0.13), 0.72 * crust.b + 0.28 * crust.r);
		ALBEDO *= (0.83 + COLOR.g * 0.9) * (1.0 - 0.22 * lip);
	}
	BACKLIGHT = ALBEDO * thinness;
	rain_finish(rain_ground.x, clamp(UV2.x, 0.0, 1.0), 0.20, ALBEDO, ROUGHNESS);
}
