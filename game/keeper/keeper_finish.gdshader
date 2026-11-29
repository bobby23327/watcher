shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;
#define PAINTED_FORM_LIGHT
#include "res://world/weather/solar_land_light.gdshaderinc"
#include "res://world/materials/impasto.gdshaderinc"

uniform sampler2D workwear_grain : repeat_enable, filter_linear_mipmap_anisotropic;
uniform bool spatial_leather = false;
uniform bool spatial_workwear = false;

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

// The two UV streams carry the coordinates in which the cloth and gloves were cut.
vec3 material_planes(vec3 point) {
	vec3 planes = abs(cross(dFdx(point), dFdy(point)));
	planes /= max(max(planes.x, max(planes.y, planes.z)), 1e-16);
	planes *= planes;
	return planes / max(dot(planes, vec3(1.0)), 1e-8);
}

vec3 glove_sample(vec3 point) {
	vec3 planes = material_planes(point);
	vec3 grain = point / 0.068, brush = point / 0.47;
	vec3 sample_x = vec3(texture(workwear_grain, grain.yz).g, texture(impasto_tile, brush.zy).ba);
	vec3 sample_y = vec3(texture(workwear_grain, grain.zx).g, texture(impasto_tile, brush.zx).ba);
	vec3 sample_z = vec3(texture(workwear_grain, grain.xy).g, texture(impasto_tile, brush.xy).ba);
	return sample_x * planes.x + sample_y * planes.y + sample_z * planes.z;
}

vec3 fabric_sample(vec2 uv, vec2 finish) {
	vec3 grain = texture(workwear_grain, uv / 0.068).rgb;
	float hide = smoothstep(0.48, 0.53, finish.x) * (1.0 - smoothstep(0.63, 0.68, finish.x));
	float relief = mix(mix(grain.r, grain.g, hide), grain.b, finish.y);
	return vec3(relief, texture(impasto_tile, uv.yx / 0.62).ba);
}

vec3 workwear_sample(vec3 point, vec2 finish) {
	vec3 planes = material_planes(point);
	return fabric_sample(point.yz, finish) * planes.x
		+ fabric_sample(point.zx, finish) * planes.y
		+ fabric_sample(point.xy, finish) * planes.z;
}

vec3 sewn_normal(vec3 normal, vec3 position, float height) {
	vec3 dx = dFdx(position), dy = dFdy(position);
	vec3 u = cross(dy, normal), v = cross(normal, dx);
	float det = dot(dx, u);
	vec3 slope = (u * dFdx(height) + v * dFdy(height)) * sign(det);
	return normalize(normal - slope / max(abs(det), 1e-10));
}

void fragment() {
	vec3 sample_data;
	vec2 finish = UV2;
	vec2 stitches = vec2(0.0);
	if (spatial_leather) {
		vec3 rest = vec3(UV, UV2.x);
		sample_data = glove_sample(rest);
		stitches = dorsal_stitching(rest) + thumb_gusset(rest);
		finish = vec2(UV2.y, 0.0);
	} else if (spatial_workwear) {
		finish = vec2(UV2.y, COLOR.a);
		sample_data = workwear_sample(vec3(UV, UV2.x), finish);
	} else {
		sample_data = fabric_sample(UV, finish);
	}
	float relief = sample_data.x;
	PaintSample brush = PaintSample(vec3(0.0), sample_data.y, sample_data.z);
	vec3 cloth = broken_color(COLOR.rgb, brush.pigment) * (0.92 + 0.18 * relief);
	ALBEDO = laid_pigment(cloth, brush, mix(0.91, 0.35, finish.y));
	ALBEDO *= (1.0 - 0.16 * stitches.x) * (vec3(1.0) + vec3(0.70, 0.55, 0.35) * stitches.y);
	METALLIC = finish.y;
	ROUGHNESS = clamp(finish.x + (0.5 - relief) * 0.15 + 0.10 * (0.5 - brush.ridge), 0.1, 0.98);
	float height = relief * 0.00013 + brush.ridge * 0.00040 + dot(stitches, vec2(0.0005, 0.0002));
	NORMAL = sewn_normal(NORMAL, VERTEX, height);
	SPECULAR = spatial_leather ? 0.43 : 0.50;
	vec3 world_point = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	painted_form_strength = mix(0.87, 0.45, METALLIC);
	land_sun_visibility = surface_directional_transmission(world_point, solar_direction);
	land_specular = SPECULAR;
	IRRADIANCE = land_sky_fill(NORMAL, INV_VIEW_MATRIX, world_point);
}
