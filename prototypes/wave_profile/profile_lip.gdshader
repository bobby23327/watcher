shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/sea_sky_reflection.gdshaderinc"
#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"
#define AERATED_FOAM_LIGHT
#include "res://world/weather/sea_cloud_light.gdshaderinc"

uniform sampler2D section_map : repeat_disable, filter_linear;
uniform sampler2D section_slopes : repeat_disable, filter_linear;
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
uniform float life : hint_range(0.0, 1.0) = 0.58;
const float MATERIAL_SPAN = 1.10;
const float MATERIAL_ORIGIN = -0.52;
const float ROOT_SINK = 0.04;
const float VERTICAL_SCALE = 0.76;
const float PEEL_FRACTION = 0.065;
const vec2 GRAIN_PER_M = vec2(0.27, 0.35);
varying vec2 material_uv;
varying vec2 grain_axes;
varying vec3 lip_world;
varying vec3 base_forward;
varying vec3 base_tangent;
varying vec3 advance;
varying float energy;
varying float section_width;
varying float seed;

vec2 lut_uv(vec2 uv) {
	vec2 size = vec2(textureSize(section_map, 0));
	return (clamp(uv, vec2(0.0), vec2(1.0)) * (size - 1.0) + 0.5) / size;
}

vec3 base_derivative(vec2 along, mat2 jacobian, vec2 gradient, vec2 offshore_slope) {
	vec2 dxz = jacobian * along;
	return vec3(dxz.x, dot(gradient, along) + dot(offshore_slope, dxz), dxz.y);
}

void vertex() {
	vec2 forward = normalize(MODEL_MATRIX[2].xz);
	vec2 tangent = normalize(MODEL_MATRIX[0].xz);
	section_width = length(MODEL_MATRIX[2].xz);
	seed = INSTANCE_CUSTOM.b;
	float u = VERTEX.z + 0.5;
	float across = VERTEX.x;
	material_uv = lut_uv(vec2(u, life + PEEL_FRACTION * across * sin(PI * life)));
	vec2 change = textureLod(section_map, material_uv, 0.0).rg;
	float abscissa = section_width * (MATERIAL_ORIGIN + MATERIAL_SPAN * u);
	vec2 source = MODEL_MATRIX[3].xz + MODEL_MATRIX[0].xz * across + forward * (INSTANCE_CUSTOM.g * across * across + abscissa);
	vec3 surface;
	vec2 gradient;
	mat2 jacobian;
	sample_swell_surface(source, swell_grid_span_at(source), surface, gradient, jacobian);
	vec2 anchor = source + surface.xz;
	float depth_m = coastal_bed_depth_m(anchor) + offshore_height(anchor);
	float unstable = swell_breaking_weight(surface.y, 1.0 - determinant(jacobian), ocean_world_gradient(jacobian, gradient), depth_m);
	energy = INSTANCE_CUSTOM.r * (1.0 - smoothstep(0.16, 1.0, abs(across))) * smoothstep(0.04, 0.70, unstable);
	advance = vec3(forward.x, 0.0, forward.y);
	vec2 xz = anchor + forward * section_width * energy * change.x;
	vec3 offshore = offshore_surface(xz);
	lip_world = vec3(xz.x, offshore.x + surface.y + section_width * (energy * VERTICAL_SCALE * change.y - ROOT_SINK), xz.y);
	base_forward = base_derivative(forward, jacobian, gradient, offshore.yz);
	base_tangent = base_derivative(tangent, jacobian, gradient, offshore.yz);
	grain_axes = vec2(dot(source, forward), dot(source, tangent));
	VERTEX = (VIEW_MATRIX * vec4(lip_world, 1.0)).xyz;
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}

float foam_coverage(vec3 grain, float generation) {
	float clump = texture(breakup, grain_axes * vec2(0.24, 0.105) + seed).r;
	float bubbles = texture(wind_sea_detail, grain_axes * vec2(0.83, 0.68) + 0.19 * grain.rg + seed).b;
	float lather = 0.34 + 0.32 * grain.b + 0.34 * bubbles;
	float ridge = generation * energy + 0.46 * (clump - 0.50);
	float soft_edge = max(0.06, fwidth(ridge));
	return lather * smoothstep(0.14 - soft_edge, 0.88 + soft_edge, ridge);
}

void fragment() {
	vec4 profile = texture(section_map, material_uv);
	vec2 derivative = texture(section_slopes, material_uv).rg;
	vec3 du = base_forward * MATERIAL_SPAN + energy * (advance * derivative.x + vec3(0.0, VERTICAL_SCALE * derivative.y, 0.0));
	vec3 n = normalize(mat3(VIEW_MATRIX) * cross(base_tangent, du));
	NORMAL = dot(n, VIEW) < 0.0 ? -n : n;
	vec3 grain = texture(wind_sea_detail, grain_axes * GRAIN_PER_M + seed).rgb;
	float froth = foam_coverage(grain, profile.b);
	NORMAL = normalize(NORMAL + mat3(VIEW_MATRIX) * (advance * (grain.r - 0.5) + normalize(base_tangent) * (grain.g - 0.5)) * 0.24);
	float cavity = smoothstep(0.0, 0.65, -normalize(du).y) * (1.0 - froth);
	vec3 eye = normalize(CAMERA_POSITION_WORLD - lip_world);
	float transmit = exp(-7.0 * section_width * profile.a) * pow(max(0.0, dot(-eye, sea_scatter_to_sun)), 2.0);
	ALBEDO = mix(vec3(0.018, 0.087, 0.089) * (1.0 - 0.42 * cavity), AERATED_CORE_ALBEDO, froth);
	ROUGHNESS = mix(0.21, 0.76, froth);
	SPECULAR = 0.34;
	vec3 world_n = mat3(INV_VIEW_MATRIX) * NORMAL;
	vec3 reflected = reflect(-eye, world_n);
	vec3 sky = sea_sky_radiance(reflected, ROUGHNESS, squall, 0.0) * smoothstep(-0.18, 0.22, reflected.y);
	EMISSION = sea_sky_fill * ALBEDO + (1.0 - froth) * (vec3(0.015, 0.15, 0.10) * transmit + sky * (1.0 - sea_surface_transmission(abs(dot(world_n, eye)))));
	sea_sun_visibility = sea_cloud_transmission(lip_world);
	sea_foam_light = vec2(froth, 0.0);
	// The overturned sheet must depth-test against itself when the near and far walls overlap.
	ALPHA_SCISSOR_THRESHOLD = 0.5;
	ALPHA = smoothstep(0.0, 0.04, section_width * (energy * VERTICAL_SCALE * profile.g - ROOT_SINK));
}
