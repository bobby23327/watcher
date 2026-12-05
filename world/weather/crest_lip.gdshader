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

uniform sampler2D whitewater_density : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D crest_ligaments : repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap_anisotropic;
uniform vec3 sea_sky_fill = vec3(0.31, 0.39, 0.43);
const float ROOT_SUBMERGENCE = 0.15;
const float NOSE_FORWARD_REACH = 0.75;
const float CROWN_HEIGHT = 0.45;
const float MAX_FREEBOARD_RATIO = 0.23;
const vec2 ATTACHMENT_BLEND_M = vec2(0.025, 0.20);
const vec2 EYE_CROSSING_FADE_M = vec2(1.4, 4.8);
const vec2 FROTH_BODY_TILES_PER_M = vec2(0.40, 0.46);
const vec2 FROTH_LACE_TILES_PER_M = vec2(0.79, 0.63);
const vec2 FROTH_GRAIN_TILES_PER_M = vec2(1.45, 1.13);
const vec2 FROTH_DETAIL_FOOTPRINT_M = vec2(0.045, 0.24);
const vec2 GRAZING_RIM_BLEND = vec2(0.04, 0.42);
const vec2 CURL_SPAN_FREQUENCIES = vec2(2.1, 3.8);
const vec2 CURL_PHASE_AMPLITUDES = vec2(0.40, 0.16);
const vec3 FROTH_POCKET_ALBEDO = vec3(0.45, 0.59, 0.62);
varying vec2 lip_coordinates;
varying float crown;
varying float lip_energy;
varying flat float lip_seed;
varying flat float lip_age;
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

vec2 curling_section(float section, float along_m, float seed, float age) {
	vec2 phase = along_m * CURL_SPAN_FREQUENCIES + TAU * seed * vec2(1.0, 2.4);
	float stagger = dot(sin(phase), CURL_PHASE_AMPLITUDES) + mix(-0.29, 0.38, age);
	// The lip rolls at different rates along the ridge while its two edges stay attached.
	return vec2(section + section * (1.0 - section) * stagger, 1.0 + (1.0 - 2.0 * section) * stagger);
}

vec3 curl_normal(CrestVertex strip, vec2 slope, float strength, float section_slope) {
	float bend = PI * strip.section;
	float travel = 1.10 + strength * NOSE_FORWARD_REACH * PI * sin(2.0 * bend) * section_slope;
	float lift = 1.10 * dot(slope, strip.forward) + strength * CROWN_HEIGHT * PI * cos(bend) * section_slope;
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

float breaking_lip_energy(CrestVertex strip, vec3 point, float unstable, float depth_m, float mean_height, vec3 eye, float strength) {
	vec3 crest_position = point + vec3(0.0, mean_height, 0.0);
	float clear_eye = smoothstep(EYE_CROSSING_FADE_M.x, EYE_CROSSING_FADE_M.y, distance(crest_position, eye));
	float wet = smoothstep(-0.03, 0.45, depth_m + point.y);
	return strength * strip.span_fade * smoothstep(0.04, 0.70, unstable) * wet * clear_eye;
}

void vertex() {
	mat4 frame = coast_from_world * MODEL_MATRIX;
	CrestVertex strip = lip_section(VERTEX.xz, frame, INSTANCE_CUSTOM);
	lip_seed = INSTANCE_CUSTOM.b;
	lip_age = INSTANCE_CUSTOM.a;
	float along_m = VERTEX.x * length(frame[0].xz);
	vec2 curl = curling_section(strip.section, along_m, lip_seed, lip_age);
	strip.section = curl.x;
	lip_coordinates = vec2(along_m, strip.section * strip.width);
	vec3 displacement;
	vec2 gradient;
	mat2 mapping;
	float span = swell_grid_span_at(strip.source);
	vec4 hill;
	mat2 unrestricted_mapping;
	float attenuation = sample_breaking_surface(strip.source, span, wave_clock, displacement, gradient, mapping, hill, unrestricted_mapping);
	vec3 point = vec3(strip.source.x, 0.0, strip.source.y) + displacement;
	vec2 slope = ocean_world_gradient(mapping, gradient);
	float mean_height = mix(u_WaveEnvelope, u_TideLevel + offshore_height(point.xz), attenuation);
	vec3 coast_eye = (coast_from_world * vec4(CAMERA_POSITION_WORLD, 1.0)).xyz;
	float depth_m = coastal_bed_depth_m(point.xz) + mean_height;
	float unstable = parcel_breaking_weight(strip.source, hill, displacement.y, unrestricted_mapping, gradient, depth_m);
	lip_energy = breaking_lip_energy(strip, point, unstable, depth_m, mean_height, coast_eye, INSTANCE_CUSTOM.r);
	float roll = sin(PI * strip.section);
	float exposed = lift_lip(strip, mapping, span, roll, lip_energy, point);
	vec3 offshore = tide_mean_surface(point.xz, attenuation);
	point.y += offshore.x;
	slope += offshore.yz;
	crown = roll * smoothstep(0.14, 0.54, strip.section);
	lip_world = (inverse(coast_from_world) * vec4(point, 1.0)).xyz;
	VERTEX = (VIEW_MATRIX * vec4(lip_world, 1.0)).xyz;
	NORMAL = normalize(mat3(VIEW_MATRIX) * transpose(mat3(coast_from_world)) * curl_normal(strip, slope, lip_energy, curl.y));
	lip_energy *= exposed;
	POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
}

struct LipFoam {
	float cover;
	float body;
	float air;
};

LipFoam sample_lip_foam(mat2 footprint) {
	const vec2 DRAIN_M = vec2(0.43, 0.82);
	const vec2 SEED_OFFSETS = vec2(3.7, 5.9);
	vec2 p = lip_coordinates + lip_seed * SEED_OFFSETS;
	vec2 broad_uv = (p - vec2(0.0, lip_age * DRAIN_M.x)) * FROTH_BODY_TILES_PER_M;
	float broad = textureGrad(whitewater_density, broad_uv, footprint[0] * FROTH_BODY_TILES_PER_M,
			footprint[1] * FROTH_BODY_TILES_PER_M).r;
	float body = smoothstep(0.24, 0.72, broad);
	float pixel_m = max(length(footprint[0]), length(footprint[1]));
	float resolved = 1.0 - smoothstep(FROTH_DETAIL_FOOTPRINT_M.x, FROTH_DETAIL_FOOTPRINT_M.y, pixel_m);
	float strands = 0.48;
	float bubbles = 0.5;
	if (resolved > 0.0) {
		vec2 pulled = p + (broad - 0.5) * vec2(0.29, 0.25) - vec2(0.0, lip_age * DRAIN_M.y);
		float fibre = textureGrad(crest_ligaments, pulled * FROTH_LACE_TILES_PER_M,
				footprint[0] * FROTH_LACE_TILES_PER_M, footprint[1] * FROTH_LACE_TILES_PER_M).r;
		float grain = textureGrad(wind_sea_detail, pulled * FROTH_GRAIN_TILES_PER_M,
				footprint[0] * FROTH_GRAIN_TILES_PER_M, footprint[1] * FROTH_GRAIN_TILES_PER_M).b;
		strands = mix(strands, smoothstep(0.20, 0.65, fibre), resolved);
		bubbles = mix(bubbles, grain, resolved);
	}
	float fold = smoothstep(0.10, 0.84, crown);
	float cover = fold * mix(0.14 + 0.53 * strands, 0.96, body);
	return LipFoam(cover, body, smoothstep(0.19, 0.83, 0.66 * body + 0.34 * bubbles));
}

vec3 lip_reflection(vec3 coast, vec3 reflected, vec3 eye, float roughness, float skylight) {
	float open_sector;
	vec3 atlas_ray = wall_reflection_ray(reflected, lip_world, eye, open_sector);
	float horizon = wall_horizon_transmission(lip_world, reflected, skylight);
	vec3 sky = local_reflected_sky(lip_world * 0.001, reflected, atlas_ray, roughness, vec2(squall, 0.0), horizon, open_sector)
			* smoothstep(-0.18, 0.22, reflected.y);
	return sky * sea_sky_geometry_visibility(coast, reflected, roughness);
}

void fragment() {
	mat2 footprint = mat2(dFdx(lip_coordinates), dFdy(lip_coordinates));
	if (inside_launch(lip_world)) discard;
	vec3 coast = (coast_from_world * vec4(lip_world, 1.0)).xyz;
	if (voyage_solid_cover(voyage_obstacle_at(coast.xz)) > 0.65) discard;
	float connected = tide_pool_ocean_alpha(coast.xz, coast.y);
	if (u_TidePoolDebugMode != TIDE_DEBUG_OFF || connected < MIN_OCEAN_COVER) discard;
	LipFoam foam = sample_lip_foam(footprint);
	sea_foam_light = vec2(foam.cover, 0.60 * (1.0 - foam.body));
	vec3 pigment = mix(FROTH_POCKET_ALBEDO, AERATED_CORE_ALBEDO, foam.air);
	ALBEDO = mix(vec3(0.018, 0.087, 0.089), pigment, foam.cover);
	ROUGHNESS = mix(0.28, 0.82, foam.cover);
	SPECULAR = mix(0.34, 0.13, foam.cover);
	vec3 macro_normal = normalize(mat3(INV_VIEW_MATRIX) * NORMAL);
	vec3 to_eye = normalize(CAMERA_POSITION_WORLD - lip_world);
	float facing = abs(dot(macro_normal, to_eye));
	float fresnel = 1.0 - sea_surface_transmission(facing);
	sea_wall_skylight = wall_sky_transmission(lip_world.xz * 0.001);
	vec3 sky = lip_reflection(coast, reflect(-to_eye, macro_normal), CAMERA_POSITION_WORLD, ROUGHNESS, sea_wall_skylight);
	EMISSION = sea_sky_fill * (sea_wall_skylight / cloud_wall_light_carriers.z) * ALBEDO + sky * fresnel * (1.0 - foam.cover);
	sea_sun_visibility = sea_cloud_transmission(lip_world);
	float rim = mix(0.30, 1.0, smoothstep(GRAZING_RIM_BLEND.x, GRAZING_RIM_BLEND.y, facing));
	float opacity = mix(0.055, mix(0.42, 0.86, foam.air), foam.cover);
	ALPHA = connected * smoothstep(0.04, 0.42, lip_energy) * opacity * rim;
}
