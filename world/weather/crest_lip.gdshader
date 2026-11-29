shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never, diffuse_burley, specular_schlick_ggx, ambient_light_disabled;

#include "res://world/weather/horizon_light.gdshaderinc"
#include "res://world/weather/sea_sky_reflection.gdshaderinc"
#include "res://world/weather/crest_breaking_surface.gdshaderinc"
#include "res://world/weather/launch_waterline.gdshaderinc"
#include "res://world/weather/sea_sky_occlusion.gdshaderinc"
#include "res://world/weather/sea_scattering.gdshaderinc"
#define AERATED_FOAM_LIGHT
#include "res://world/weather/sea_cloud_light.gdshaderinc"

uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
const float ROOT_SUBMERGENCE = 0.15;
const float NOSE_FORWARD_REACH = 0.75;
const float CROWN_HEIGHT = 0.45;
const float MAX_FREEBOARD_RATIO = 0.29;
const vec2 ATTACHMENT_BLEND_M = vec2(0.025, 0.20);
const vec2 EYE_CROSSING_FADE_M = vec2(1.4, 4.8);
const vec2 LIP_GRAIN_UV_PER_M = vec2(0.27, 0.35);
const float LIP_SHADOW_STEP_M = 0.042;
varying vec2 parcel_axes;
varying vec2 sun_offset_uv;
varying float crown;
varying float lip_energy;
varying float lip_seed;
varying vec3 lip_world;

struct CrestVertex {
	vec2 source;
	vec2 forward;
	vec2 tangent;
	float width;
	float section;
	float span_fade;
};

CrestVertex lip_section(vec2 local, mat4 frame, vec4 event_data) {
	CrestVertex strip;
	strip.width = length(frame[2].xz);
	strip.forward = normalize(frame[2].xz);
	strip.tangent = normalize(frame[0].xz);
	strip.section = local.y + 0.5;
	strip.span_fade = 1.0 - smoothstep(0.16, 1.0, abs(local.x));
	float base = event_data.g * local.x * local.x + strip.width * (-0.52 + 1.10 * strip.section);
	strip.source = frame[3].xz + frame[0].xz * local.x + strip.forward * base;
	return strip;
}

vec3 curl_normal(CrestVertex strip, vec2 slope, float strength) {
	float bend = PI * strip.section;
	float travel = 1.10 + strength * NOSE_FORWARD_REACH * PI * sin(2.0 * bend);
	float lift = 1.10 * dot(slope, strip.forward) + strength * CROWN_HEIGHT * PI * cos(bend);
	vec3 along = vec3(strip.tangent.x, dot(slope, strip.tangent), strip.tangent.y);
	return normalize(cross(along, vec3(travel * strip.forward.x, lift, travel * strip.forward.y)));
}

float landing_height(CrestVertex strip, vec3 anchor, vec2 push, mat2 mapping, float span) {
	if (dot(push, push) < 0.0004) return anchor.y;
	vec2 target = strip.source + ocean_parcel_step(mapping, push);
	vec3 underlying;
	vec2 gradient;
	mat2 surface_map;
	sample_swell_surface(target, span, underlying, gradient, surface_map);
	vec2 residual = anchor.xz + push - target - underlying.xz;
	return underlying.y + dot(ocean_world_gradient(surface_map, gradient), residual);
}

float lift_lip(CrestVertex strip, mat2 mapping, float span, float roll, float energy, inout vec3 point) {
	vec2 push = strip.forward * (strip.width * NOSE_FORWARD_REACH * energy * roll * roll);
	float landing = landing_height(strip, point, push, mapping, span);
	float rise = strip.width * (CROWN_HEIGHT * energy * roll - ROOT_SUBMERGENCE);
	// A steep falling face may sit well below the emitting parcel; constrain the visible edge to its receiving surface.
	float clearance = min(point.y + rise - landing, strip.width * MAX_FREEBOARD_RATIO * energy * roll);
	point.xz += push;
	point.y = landing + clearance;
	return smoothstep(ATTACHMENT_BLEND_M.x, ATTACHMENT_BLEND_M.y, clearance);
}

void vertex() {
	CrestVertex strip = lip_section(VERTEX.xz, coast_from_world * MODEL_MATRIX, INSTANCE_CUSTOM);
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	float span = swell_grid_span_at(strip.source);
	vec4 hill;
	float attenuation = sample_breaking_surface(strip.source, span, wave_clock, displacement, gradient, mapping, hill);
	vec3 point = vec3(strip.source.x, 0.0, strip.source.y) + displacement;
	vec2 slope = ocean_world_gradient(mapping, gradient);
	float mean_height = mix(u_WaveEnvelope, u_TideLevel + offshore_height(point.xz), attenuation);
	float depth_m = coastal_bed_depth_m(point.xz) + mean_height;
	float unstable = parcel_breaking_weight(strip.source, hill, displacement.y, mapping, gradient, depth_m);
	lip_energy = INSTANCE_CUSTOM.r * strip.span_fade * smoothstep(0.04, 0.70, unstable);
	lip_energy *= smoothstep(-0.03, 0.45, depth_m + point.y);
	vec3 crest_position = vec3(point.x, point.y + mean_height, point.z);
	lip_energy *= smoothstep(EYE_CROSSING_FADE_M.x, EYE_CROSSING_FADE_M.y, distance(crest_position, (coast_from_world * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz));
	float spill = textureLod(breakup, strip.source * 0.14, 0.0).r;
	lip_energy *= mix(0.68, 1.0, smoothstep(0.30, 0.66, spill));
	float roll = sin(PI * strip.section);
	float exposed = lift_lip(strip, mapping, span, roll, lip_energy, point);
	vec3 offshore = tide_mean_surface(point.xz, attenuation);
	point.y += offshore.x;
	slope += offshore.yz;
	crown = roll * smoothstep(0.14, 0.54, strip.section);
	lip_seed = INSTANCE_CUSTOM.b;
	parcel_axes = vec2(dot(strip.source, strip.forward), dot(strip.source, strip.tangent));
	sun_offset_uv = vec2(dot(strip.forward, coastal_horizontal_direction(sea_scatter_to_sun)), dot(strip.tangent, coastal_horizontal_direction(sea_scatter_to_sun))) * LIP_GRAIN_UV_PER_M * LIP_SHADOW_STEP_M;
	lip_world = (inverse(coast_from_world) * vec4(point, 1.0)).xyz;
	VERTEX = (VIEW_MATRIX * vec4(lip_world, 1.0)).xyz;
	NORMAL = normalize(mat3(VIEW_MATRIX) * transpose(mat3(coast_from_world)) * curl_normal(strip, slope, lip_energy));
	lip_energy *= exposed;
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}

void fragment() {
	if (inside_launch(lip_world)) discard;
	vec3 coast = (coast_from_world * vec4(lip_world, 1.0)).xyz;
	float connected = tide_pool_ocean_alpha(coast.xz, coast.y);
	if (u_TidePoolDebugMode != TIDE_DEBUG_OFF || connected < MIN_OCEAN_COVER) discard;
	float clump = texture(breakup, parcel_axes * vec2(0.24, 0.105) + lip_seed).r;
	vec2 grain_uv = parcel_axes * LIP_GRAIN_UV_PER_M + vec2(lip_seed, clump * 0.08);
	vec2 grains = texture(wind_sea_detail, grain_uv).rb;
	float lit_height = texture(wind_sea_detail, grain_uv + sun_offset_uv).b;
	float lace = smoothstep(0.34, 0.77, clump + 0.78 * (grains.x - 0.5) + 0.24 * (grains.y - 0.5));
	float froth = smoothstep(0.11, 0.87, crown) * lace;
	sea_foam_light = vec2(froth, max(0.0, lit_height - grains.y));
	ALBEDO = mix(vec3(0.018, 0.087, 0.089), AERATED_CORE_ALBEDO, froth);
	ROUGHNESS = mix(0.21, 0.76, froth);
	SPECULAR = 0.34;
	vec3 macro_normal = normalize(mat3(INV_VIEW_MATRIX) * NORMAL);
	vec3 to_eye = normalize(CAMERA_POSITION_WORLD - lip_world);
	float fresnel = 1.0 - sea_surface_transmission(abs(dot(macro_normal, to_eye)));
	vec3 reflected = reflect(-to_eye, macro_normal);
	sea_wall_skylight = wall_sky_transmission(lip_world.xz * 0.001);
	float open_sector;
	vec3 atlas_ray = wall_reflection_ray(reflected, lip_world, CAMERA_POSITION_WORLD, open_sector);
	float horizon = wall_horizon_transmission(lip_world, reflected, sea_wall_skylight);
	vec3 sky = local_reflected_sky(reflected, atlas_ray, ROUGHNESS, vec2(squall, 0.0), horizon, open_sector)
			* smoothstep(-0.18, 0.22, reflected.y);
	sky *= sea_sky_geometry_visibility(coast, reflected, ROUGHNESS);
	EMISSION = sea_sky_fill * (sea_wall_skylight / cloud_wall_light_carriers.z) * ALBEDO + sky * fresnel * (1.0 - froth);
	sea_sun_visibility = sea_cloud_transmission(lip_world);
	ALPHA = connected * smoothstep(0.04, 0.42, lip_energy) * (0.085 + 0.90 * froth);
}
