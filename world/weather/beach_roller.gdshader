shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/sea_sky_reflection.gdshaderinc"
#include "res://world/weather/ocean_surface.gdshaderinc"
#include "res://world/weather/launch_waterline.gdshaderinc"
#include "res://world/weather/foam_transport_domain.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"
#define AERATED_FOAM_LIGHT
#include "res://world/weather/sea_cloud_light.gdshaderinc"

uniform sampler2D breaker_section : repeat_disable, filter_linear;
uniform sampler2D breaker_optics : repeat_disable, filter_linear;
uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
const float SECTION_SPAN = 1.10;
const float TANGENT_RANGE = 4.0;
const float ROOT_SINK_M = 0.065;
const float CONTACT_BLEND_M = 0.23;
const float MAX_PARCEL_ERROR_M = 0.045;
const float PEEL_UV_PER_M = 0.032;
const float TOE_UV_PER_M = 0.084;
varying vec2 profile_uv;
varying vec2 forward;
varying vec2 carrier_slope;
varying vec2 shape_gain;
varying float nose_lean;
varying vec3 coast_position;
varying vec3 lit_position;
varying float exposure;
varying float strength;

vec2 shoreward_at(vec2 p) {
	float cell = sounding_spacing_m();
	vec2 dx = vec2(cell, 0.0);
	vec2 gradient = vec2(surveyed_shore_distance(p + dx) - surveyed_shore_distance(p - dx),
			surveyed_shore_distance(p + dx.yx) - surveyed_shore_distance(p - dx.yx));
	return -gradient / max(0.01, length(gradient));
}

vec3 receiving_water(vec2 target, out vec2 slope) {
	vec3 disp; vec2 gradient; mat2 jac;
	float span = swell_grid_span_at(target);
	sample_swell_orbits_at(target, span, wave_clock, disp, gradient, jac);
	vec2 parcel = target - ocean_parcel_step(jac, disp.xz);
	float attenuation = sample_swell_surface(parcel, span, disp, gradient, jac);
	vec2 residual = target - parcel - disp.xz;
	if (dot(residual, residual) > MAX_PARCEL_ERROR_M * MAX_PARCEL_ERROR_M) {
		parcel += ocean_parcel_step(jac, residual);
		attenuation = sample_swell_surface(parcel, span, disp, gradient, jac);
	}
	slope = ocean_world_gradient(jac, gradient);
	vec3 mean = tide_mean_surface(target, attenuation);
	float height = disp.y + dot(slope, target - parcel - disp.xz) + mean.x;
	slope += mean.yz;
	return vec3(target.x, height, target.y);
}

vec2 face_offsets(vec2 ridge, vec2 direction, float age) {
	// Sample in coast space. Two strips sharing an endpoint always see exactly the same advancing lip.
	vec2 p = ridge - direction * (1.4 + 1.8 * age);
	float shoulder = textureLod(breakup, p * PEEL_UV_PER_M + vec2(0.19, 0.41), 1.5).r;
	float toe = textureLod(breakup, p * TOE_UV_PER_M + vec2(0.53, 0.16), 2.0).r;
	return 2.0 * vec2(shoulder, toe) - 1.0;
}

vec2 lookup_uv(float section, float age) {
	vec2 size = vec2(textureSize(breaker_section, 0));
	return (vec2(section, age) * (size - 1.0) + 0.5) / size;
}

void vertex() {
	mat4 frame = coast_from_world * MODEL_MATRIX;
	float along = VERTEX.x * 0.5 + 0.5, u = VERTEX.z + 0.5;
	vec2 ridge = frame[3].xz + frame[0].xz * VERTEX.x;
	forward = shoreward_at(ridge);
	float age = mix(INSTANCE_CUSTOM.b, INSTANCE_CUSTOM.a, along);
	vec2 offsets = face_offsets(ridge, forward, age);
	age = clamp(age + (4.0 * age * (1.0 - age)) * dot(offsets, vec2(0.16, 0.055)), 0.0, 1.0);
	float tongue = smoothstep(-0.62, -0.04, offsets.x + 0.40 * offsets.y);
	strength = mix(INSTANCE_CUSTOM.r, INSTANCE_CUSTOM.g, along) * tongue;
	profile_uv = lookup_uv(u, age);
	vec2 section = textureLod(breaker_section, profile_uv, 0.0).rg;
	float width = 2.35 * pow(clamp(strength, 0.0, 1.7), 0.76);
	float grade = abs(coastal_bed_sample(ridge + forward).a - coastal_bed_sample(ridge - forward).a) * 0.5;
	shape_gain = vec2(mix(0.73, 1.32, smoothstep(0.055, 0.28, grade)) * (1.0 + 0.20 * offsets.y),
			0.89 + 0.22 * offsets.x);
	nose_lean = dot(offsets, vec2(0.30, 0.14));
	vec2 target = ridge + forward * width * (u * SECTION_SPAN - 0.68 + shape_gain.x * section.x + nose_lean * section.y);
	vec2 slope;
	coast_position = receiving_water(target, slope);
	carrier_slope = slope;
	float column = coast_position.y - coastal_bed_sample(target).a;
	exposure = width * shape_gain.y * section.y - ROOT_SINK_M;
	strength *= smoothstep(0.0, 0.22, column) * length(forward);
	coast_position.y += exposure;
	lit_position = (inverse(coast_from_world) * vec4(coast_position, 1.0)).xyz;
	VERTEX = (VIEW_MATRIX * vec4(lit_position, 1.0)).xyz;
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}

vec3 section_normal(vec2 packed_slope, vec2 grain) {
	vec2 d = normalize(forward), t = vec2(-d.y, d.x);
	vec2 curve = TANGENT_RANGE * (2.0 * packed_slope - 1.0);
	vec2 change = shape_gain * curve;
	float travel = SECTION_SPAN + change.x + nose_lean * curve.y;
	vec3 du = vec3(travel * d.x, travel * dot(carrier_slope, d) + change.y, travel * d.y);
	vec3 dv = vec3(t.x, dot(carrier_slope, t), t.y);
	// The tangent along a fixed section coordinate includes the lift on the neighbouring tongue.
	vec3 along_lip = dFdy(coast_position) * dFdx(profile_uv.x) - dFdx(coast_position) * dFdy(profile_uv.x);
	float alignment = dot(along_lip.xz, t);
	if (abs(alignment) > 0.00001) dv = along_lip * sign(alignment);
	vec3 normal = normalize(cross(dv, du));
	return normalize(normal + vec3(grain.x, 0.0, grain.y) * 0.12);
}

vec3 reflected_sky(vec3 eye, vec3 n, float roughness, float cavity) {
	vec3 ray = reflect(-eye, n);
	return sea_sky_radiance(ray, roughness, squall, 0.0) * smoothstep(-0.08, 0.22, ray.y) * (1.0 - 0.7 * cavity);
}

void fragment() {
	if (inside_launch(lit_position)) discard;
	float wet = tide_pool_ocean_alpha(coast_position.xz, coast_position.y - exposure);
	if (u_TidePoolDebugMode != TIDE_DEBUG_OFF || wet < MIN_OCEAN_COVER || exposure <= 0.0 || strength <= 0.002) discard;
	vec4 profile = texture(breaker_optics, profile_uv);
	float clump = texture(breakup, coast_position.xz * 0.37).r;
	vec3 grain = texture(wind_sea_detail, coast_position.xz * 0.91 + clump * 0.15).rgb;
	float join = smoothstep(0.0, CONTACT_BLEND_M, exposure);
	vec3 water_normal = normalize(vec3(-carrier_slope.x, 1.0, -carrier_slope.y));
	vec3 face = normalize(mix(water_normal, section_normal(profile.rg, grain.rg - 0.5), join));
	vec3 n = normalize(transpose(mat3(coast_from_world)) * face);
	vec3 eye = normalize(CAMERA_POSITION_WORLD - lit_position);
	if (dot(n, eye) < 0.0) n = -n;
	NORMAL = normalize(mat3(VIEW_MATRIX) * n);
	float cavity = smoothstep(0.02, 0.73, -face.y);
	float field = profile.b + 0.57 * (clump - 0.5) + 0.34 * (grain.b - 0.5);
	float foam = smoothstep(0.28 - fwidth(field), 0.84 + fwidth(field), field) * smoothstep(0.02, 0.31, profile.b);
	float fresnel = 1.0 - sea_surface_transmission(abs(dot(n, eye)));
	float light = smoothstep(0.1, 0.88, dot(-eye, sea_scatter_to_sun)) * exp(-3.2 * profile.a);
	ALBEDO = mix(vec3(0.017, 0.12, 0.13) * (1.0 - 0.58 * cavity), AERATED_CORE_ALBEDO, foam);
	ROUGHNESS = mix(0.19, 0.74, foam);
	SPECULAR = 0.34;
	AO = 1.0 - 0.53 * cavity;
	EMISSION = sea_sky_fill * ALBEDO + (reflected_sky(eye, n, ROUGHNESS, cavity) * fresnel + vec3(0.022, 0.21, 0.15) * light) * (1.0 - foam) * AO;
	sea_sun_visibility = sea_cloud_transmission(lit_position);
	sea_foam_light = vec2(foam, max(0.0, clump - grain.b));
	float film = mix(0.23 + 0.45 * fresnel + 0.28 * cavity, 0.96, foam);
	float frayed_toe = smoothstep(0.86, 1.0, profile_uv.x) * (1.0 - foam) * (0.82 - 0.47 * clump);
	ALPHA = wet * join * smoothstep(0.015, 0.40, strength) * film * (1.0 - frayed_toe);
}
