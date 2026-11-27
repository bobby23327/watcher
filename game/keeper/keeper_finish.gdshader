shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#include "res://world/materials/impasto.gdshaderinc"

uniform sampler2D workwear_grain : repeat_enable, filter_linear_mipmap_anisotropic;

void fragment() {
	// The workshop bakes metre-scaled UVs and roughness/metalness in UV2.
	// Both the textile grain and the larger brush marks stay sewn to the moving panel.
	vec3 grain = texture(workwear_grain, UV / 0.068).rgb;
	vec4 paint = texture(impasto_tile, UV / 0.39);
	float hide = smoothstep(0.48, 0.53, UV2.x) * (1.0 - smoothstep(0.63, 0.68, UV2.x));
	float relief = mix(mix(grain.r, grain.g, hide), grain.b, UV2.y);
	vec3 dyed = broken_color(COLOR.rgb, paint.a) * (0.81 + 0.41 * relief);
	ALBEDO = dyed;
	METALLIC = UV2.y;
	ROUGHNESS = clamp(UV2.x + (0.5 - relief) * 0.20 + 0.07 * (paint.b - 0.5), 0.1, 0.98);
	vec3 dx = dFdx(VERTEX), dy = dFdy(VERTEX);
	vec3 u = cross(dy, NORMAL), v = cross(NORMAL, dx);
	float det = dot(dx, u);
	float height = relief * 0.00021 + paint.b * 0.00032;
	vec3 slope = (u * dFdx(height) + v * dFdy(height)) * sign(det);
	NORMAL = normalize(max(abs(det), 1e-10) * NORMAL - slope);
}
