shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#include "res://world/materials/impasto.gdshaderinc"

uniform sampler2D workwear_grain : repeat_enable, filter_linear_mipmap_anisotropic;
uniform bool spatial_leather = false;

void fragment() {
	float base_roughness = UV2.x;
	float metalness = UV2.y;
	float relief;
	vec2 paint;
	if (spatial_leather) {
		// Rest-space coordinates keep the grain continuous around the fingers and fixed during skinning.
		vec3 grain_position = vec3(UV, UV2.x) / 0.068;
		vec3 brush_position = vec3(UV, UV2.x) / 0.39;
		relief = (texture(workwear_grain, grain_position.xy).g + texture(workwear_grain, grain_position.yz).g +
			texture(workwear_grain, grain_position.zx).g) / 3.0;
		paint = (texture(impasto_tile, brush_position.xy).ba + texture(impasto_tile, brush_position.yz).ba +
			texture(impasto_tile, brush_position.zx).ba) / 3.0;
		base_roughness = UV2.y;
		metalness = 0.0;
	} else {
		vec3 grain = texture(workwear_grain, UV / 0.068).rgb;
		paint = texture(impasto_tile, UV / 0.39).ba;
		float hide = smoothstep(0.48, 0.53, UV2.x) * (1.0 - smoothstep(0.63, 0.68, UV2.x));
		relief = mix(mix(grain.r, grain.g, hide), grain.b, UV2.y);
	}
	ALBEDO = broken_color(COLOR.rgb, paint.y) * (0.81 + 0.41 * relief);
	METALLIC = metalness;
	ROUGHNESS = clamp(base_roughness + (0.5 - relief) * 0.20 + 0.07 * (paint.x - 0.5), 0.1, 0.98);
	vec3 dx = dFdx(VERTEX), dy = dFdy(VERTEX);
	vec3 u = cross(dy, NORMAL), v = cross(NORMAL, dx);
	float det = dot(dx, u);
	float height = relief * 0.00021 + paint.x * 0.00032;
	vec3 slope = (u * dFdx(height) + v * dFdy(height)) * sign(det);
	NORMAL = normalize(max(abs(det), 1e-10) * NORMAL - slope);
}
