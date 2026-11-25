shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/sea_sky_reflection.gdshaderinc"
#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"
#define AERATED_FOAM_LIGHT
#include "res://world/weather/sea_cloud_light.gdshaderinc"

uniform sampler2D section_map : repeat_disable, filter_linear;
uniform sampler2D section_slopes : repeat_disable, filter_linear;
uniform sampler2D shore_guide : repeat_disable, filter_linear;
uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap;
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
uniform float life : hint_range(0.0, 1.0) = 0.58;
uniform bool use_front_age = false;
const float SECTION_SPAN = 1.10;
const float SECTION_START = -0.52;
const float HEIGHT_SCALE = 0.62;
const float ROOT_SINK_M = 0.095;
const float SOUTH_BAY_FFT_SPAN_M = 0.80;
const vec2 GUIDE_ORIGIN = vec2(-40.0, 8.0);
const float TANGENT_RANGE = 4.0;
const float MAX_OPTICAL_THICKNESS = 0.20;
varying vec2 section_uv;
varying vec2 axes;
varying vec3 lip_world;
varying vec3 carrier_forward;
varying vec3 carrier_tangent;
varying vec3 advance;
varying float weight;
varying float exposure;
varying float width_m;
varying float cloud_light;

vec2 section_texel(float u, float phase) {
	const vec2 size = vec2(64.0, 128.0);
	return (clamp(vec2(u, phase), vec2(0.0), vec2(1.0)) * (size - 1.0) + 0.5) / size;
}

float break_phase(float along, float seed, vec4 coast, float age) {
	float ramp = sin(PI * age);
	float shore_progress = smoothstep(2.0, 26.0, max(coast.r, 0.0));
	float peel = along * (0.24 + 0.07 * seed) + 0.055 * sin(along * 2.6 + seed * TAU);
	return age + ramp * (peel + 0.07 * (0.5 - shore_progress));
}

float bay_exposure(vec4 coast, vec2 forward) {
	float shallow_band = smoothstep(-0.5, 1.3, coast.r) * (1.0 - smoothstep(24.0, 45.0, coast.r));
	float incidence = smoothstep(-0.1, 0.55, dot(forward, -coast.gb));
	return coast.a * shallow_band * incidence;
}

vec3 surface_tangent(vec2 direction, mat2 jacobian, vec2 gradient, vec2 bed_slope) {
	vec2 xz = jacobian * direction;
	return vec3(xz.x, dot(gradient, direction) + dot(bed_slope, xz), xz.y);
}

void vertex() {
	float along = VERTEX.x, u = VERTEX.z + 0.5;
	width_m = length(MODEL_MATRIX[2].xz);
	vec2 d = MODEL_MATRIX[2].xz / width_m, t = normalize(MODEL_MATRIX[0].xz);
	vec2 source = MODEL_MATRIX[3].xz + MODEL_MATRIX[0].xz * along + d * (INSTANCE_CUSTOM.g * along * along + width_m * (SECTION_START + SECTION_SPAN * u));
	vec4 coast = textureLod(shore_guide, (source - GUIDE_ORIGIN) / vec2(textureSize(shore_guide, 0)), 0.0);
	section_uv = section_texel(u, break_phase(along, INSTANCE_CUSTOM.b, coast, use_front_age ? INSTANCE_CUSTOM.a : life));
	vec2 change = textureLod(section_map, section_uv, 0.0).rg;
	vec3 surface; vec2 gradient; mat2 jacobian;
	sample_swell_surface(source, SOUTH_BAY_FFT_SPAN_M, surface, gradient, jacobian);
	vec2 anchor = source + surface.xz;
	vec2 slope = ocean_world_gradient(jacobian, gradient);
	vec3 bed = offshore_surface(anchor);
	float depth_m = coastal_bed_depth_m(anchor) + bed.x;
	float unstable = swell_breaking_weight(surface.y, 1.0 - determinant(jacobian), slope, depth_m);
	float tip_taper = 1.0 - smoothstep(0.10, 1.0, abs(along));
	weight = INSTANCE_CUSTOM.r * tip_taper * bay_exposure(coast, d) * smoothstep(0.035, 0.53, unstable);
	advance = vec3(d.x, 0.0, d.y);
	vec2 push = d * width_m * weight * change.x;
	exposure = width_m * weight * HEIGHT_SCALE * change.y - ROOT_SINK_M;
	lip_world = vec3(anchor.x + push.x, surface.y + bed.x + dot(slope + bed.yz, push) + exposure, anchor.y + push.y);
	carrier_forward = surface_tangent(d, jacobian, gradient, bed.yz);
	carrier_tangent = surface_tangent(t, jacobian, gradient, bed.yz);
	advance.y = dot(slope + bed.yz, d);
	axes = vec2(dot(source, d), dot(source, t)) + INSTANCE_CUSTOM.b * 11.0;
	cloud_light = sea_cloud_transmission(lip_world);
	VERTEX = (VIEW_MATRIX * vec4(lip_world, 1.0)).xyz;
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}

vec3 lip_sky(vec3 ray) {
	if (!sea_sky_bound) return maritime_atmosphere(ray, squall, 0.0);
	vec2 p = ray.xz / max(0.001, abs(ray.x) + max(0.0, ray.y) + abs(ray.z));
	vec2 uv = 0.5 + 0.5 * vec2(p.x + p.y, p.x - p.y);
	vec3 sky = texture(sea_sky_current, uv).rgb;
	if (sea_sky_blend < 1.0) sky = mix(texture(sea_sky_previous, uv).rgb, sky, sea_sky_blend);
	return sky * smoothstep(-0.12, 0.08, ray.y);
}

vec2 foam_cells(vec3 grain, float clump, float source) {
	float coverage = source * sqrt(max(weight, 0.0));
	float impact = smoothstep(0.53, 0.74, section_uv.y);
	float field = coverage + (clump - 0.52) * 1.7 + 0.30 * (grain.r - 0.5);
	field += 0.15 * grain.b - mix(0.55, 0.39, impact);
	float edge = max(0.05, fwidth(field));
	float bubbles = smoothstep(0.28, 0.72, 0.55 * grain.r + 0.30 * grain.g + 0.15 * grain.b);
	return vec2(smoothstep(-edge, 0.32 + edge, field) * smoothstep(0.10, 0.42, coverage), bubbles);
}

float lip_opacity(float join, float clump, float fresnel, float cavity, float foam) {
	float rim = 1.0 - smoothstep(0.90, 1.0, section_uv.x) * (1.0 - smoothstep(0.25, 0.70, clump));
	return join * rim * mix(0.10 + 0.39 * fresnel + 0.09 * cavity, 0.94, foam);
}

void fragment() {
	float join = smoothstep(-0.015, 0.11, exposure);
	if (join <= 0.0 || weight <= 0.001) discard;
	vec4 optical = texture(section_slopes, section_uv);
	vec2 slope = (2.0 * optical.rg - 1.0) * TANGENT_RANGE;
	vec3 du = carrier_forward * SECTION_SPAN + weight * (advance * slope.x + vec3(0.0, HEIGHT_SCALE * slope.y, 0.0));
	vec3 normal = normalize(cross(carrier_tangent, du));
	float clump = texture(breakup, axes * vec2(0.28, 0.14)).r;
	vec3 wind = texture(wind_sea_detail, axes * vec2(1.24, 0.77) + vec2(0.17, 0.13) * clump).rgb;
	vec2 foam = foam_cells(wind, clump, optical.b);
	vec3 ripple = normalize(carrier_tangent) * (wind.g - 0.5) + normalize(advance) * (wind.r - 0.5);
	vec3 n = normalize(mat3(VIEW_MATRIX) * (normal + ripple * mix(0.19, 0.07, foam.x)));
	NORMAL = dot(n, VIEW) < 0.0 ? -n : n;
	vec3 world_n = mat3(INV_VIEW_MATRIX) * NORMAL;
	vec3 eye = normalize(CAMERA_POSITION_WORLD - lip_world);
	float fresnel = 1.0 - sea_surface_transmission(abs(dot(world_n, eye)));
	float cavity = smoothstep(0.05, 0.80, -normal.y);
	float transmission = exp(-9.0 * width_m * optical.a * MAX_OPTICAL_THICKNESS) * smoothstep(0.25, 0.94, dot(-eye, sea_scatter_to_sun));
	ALBEDO = mix(vec3(0.016, 0.081, 0.092) * (1.0 - 0.45 * cavity), mix(vec3(0.56, 0.68, 0.70), AERATED_CORE_ALBEDO, foam.y), foam.x);
	ROUGHNESS = mix(0.18, 0.77, foam.x);
	SPECULAR = 0.34;
	EMISSION = sea_sky_fill * ALBEDO + (1.0 - foam.x) * (lip_sky(reflect(-eye, world_n)) * fresnel + vec3(0.026, 0.18, 0.14) * transmission);
	sea_sun_visibility = cloud_light;
	sea_foam_light = vec2(foam.x, 0.28 * (1.0 - foam.y));
	ALPHA = lip_opacity(join, clump, fresnel, cavity, foam.x);
}
