shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#include "res://world/materials/impasto.gdshaderinc"

uniform sampler2D workwear_grain : repeat_enable, filter_linear_mipmap_anisotropic;
uniform bool spatial_leather = false;

// Three sewn darts fan out over the metacarpals. Coordinates are in metres in the relaxed glove.
vec2 dorsal_stitching(vec3 p) {
	float run = (p.z - 0.012) / 0.064;
	float extent = smoothstep(0.0, 0.09, run) * (1.0 - smoothstep(0.90, 1.0, run));
	extent *= smoothstep(0.005, 0.015, p.y);
	float spacing = mix(0.013, 0.022, clamp(run, 0.0, 1.0));
	float distance_to_dart = abs(p.x - spacing * clamp(round(p.x / spacing), -1.0, 1.0));
	float footprint = max(fwidth(p.x), 0.00012);
	float welt = 1.0 - smoothstep(0.0008, 0.0018 + footprint, distance_to_dart);
	float thread = 1.0 - smoothstep(0.00018, 0.00040 + footprint, abs(distance_to_dart - 0.0012));
	float dash = 0.5 + 0.5 * cos(TAU * p.z / 0.0035);
	thread *= mix(smoothstep(0.2, 0.7, dash), 0.5, smoothstep(0.0008, 0.002, fwidth(p.z)));
	return vec2(welt, thread) * extent * (1.0 - smoothstep(0.0015, 0.005, footprint));
}

vec2 thumb_gusset(vec3 p) {
	float run = clamp((p.z - 0.008) / 0.066, 0.0, 1.0);
	float extent = smoothstep(0.0, 0.10, run) * (1.0 - smoothstep(0.9, 1.0, run));
	extent *= 1.0 - smoothstep(-0.014, -0.006, p.y);
	float seam_x = mix(-0.024, -0.032, run) + 0.023 * sin(PI * run);
	float d = p.x - seam_x;
	float aa = max(fwidth(d), 0.00012);
	float welt = 1.0 - smoothstep(0.0007, 0.0015 + aa, abs(d));
	float row = 1.0 - smoothstep(0.0002, 0.00045 + aa, abs(d + 0.0014));
	float dash = 0.5 + 0.5 * cos(TAU * p.z / 0.0035);
	return vec2(welt, row * dash) * extent * (1.0 - smoothstep(0.0015, 0.005, aa));
}

void fragment() {
	float base_roughness = UV2.x;
	float metalness = UV2.y;
	float relief;
	vec2 paint;
	vec2 stitches = vec2(0.0);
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
		stitches = dorsal_stitching(vec3(UV, UV2.x)) + thumb_gusset(vec3(UV, UV2.x));
	} else {
		vec3 grain = texture(workwear_grain, UV / 0.068).rgb;
		paint = texture(impasto_tile, UV / 0.39).ba;
		float hide = smoothstep(0.48, 0.53, UV2.x) * (1.0 - smoothstep(0.63, 0.68, UV2.x));
		relief = mix(mix(grain.r, grain.g, hide), grain.b, UV2.y);
	}
	ALBEDO = broken_color(COLOR.rgb, paint.y) * (0.81 + 0.41 * relief);
	ALBEDO *= (1.0 - 0.16 * stitches.x) * (vec3(1.0) + vec3(0.70, 0.55, 0.35) * stitches.y);
	METALLIC = metalness;
	ROUGHNESS = clamp(base_roughness + (0.5 - relief) * 0.20 + 0.07 * (paint.x - 0.5), 0.1, 0.98);
	vec3 dx = dFdx(VERTEX), dy = dFdy(VERTEX);
	vec3 u = cross(dy, NORMAL), v = cross(NORMAL, dx);
	float det = dot(dx, u);
	float height = relief * 0.00021 + paint.x * 0.00032 + dot(stitches, vec2(0.0005, 0.0002));
	vec3 slope = (u * dFdx(height) + v * dFdy(height)) * sign(det);
	NORMAL = normalize(max(abs(det), 1e-10) * NORMAL - slope);
}
