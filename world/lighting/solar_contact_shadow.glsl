#[versions]
plain = "";
msaa = "#define CONTACT_MSAA";

#[vertex]
#version 450
#include "res://world/weather/cloud_rendering/cloud_resolve_vertex.gdshaderinc"

#[fragment]
#version 450
VERSION_DEFINES

layout(std140, set=0, binding=0) uniform ContactCamera {
	mat4 clip_from_view;
	mat4 view_from_clip;
	vec4 sun_view_strength;
};
#ifdef CONTACT_MSAA
layout(set=0, binding=1) uniform sampler2DMS contact_depth;
#else
layout(set=0, binding=1) uniform sampler2D contact_depth;
#endif
layout(location=0) out vec4 contact_mask;

const int CONTACT_STEPS = 8;
const float CONTACT_START_M = 0.025;
const float CONTACT_LENGTH_M = 0.55;
const float MIN_THICKNESS_M = 0.008;
const float MAX_THICKNESS_M = 0.09;
const float CONTACT_END_M = 24.0;
const float CONTACT_FADE_M = 16.0;

float depth_at(ivec2 px) {
#ifdef CONTACT_MSAA
	return texelFetch(contact_depth, px, gl_SampleID).r;
#else
	return texelFetch(contact_depth, px, 0).r;
#endif
}

vec3 view_at(vec2 uv, float depth) {
	vec4 point = view_from_clip * vec4(uv * 2.0 - 1.0, depth, 1.0);
	return point.xyz / point.w;
}

float trace_contact(vec3 surface, vec2 extent) {
	for (int i = 0; i < CONTACT_STEPS; ++i) {
		float along = (float(i) + 0.5) / float(CONTACT_STEPS);
		vec3 point = surface + sun_view_strength.xyz * mix(CONTACT_START_M, CONTACT_LENGTH_M, along);
		vec4 clip = clip_from_view * vec4(point, 1.0);
		if (clip.w <= 0.0) break;
		vec2 uv = clip.xy / clip.w * 0.5 + 0.5;
		if (any(lessThan(uv, vec2(0.0))) || any(greaterThanEqual(uv, vec2(1.0)))) break;
		float depth = depth_at(ivec2(uv * extent));
		if (depth <= 0.0) continue;
		float over = view_at(uv, depth).z - point.z;
		if (over > MIN_THICKNESS_M && over < MAX_THICKNESS_M) {
			float valid = smoothstep(MIN_THICKNESS_M, 2.0 * MIN_THICKNESS_M, over);
			valid *= 1.0 - smoothstep(0.5 * MAX_THICKNESS_M, MAX_THICKNESS_M, over);
			return valid * (1.0 - along * along);
		}
	}
	return 0.0;
}

void main() {
	ivec2 pixel = ivec2(gl_FragCoord.xy);
	float depth = depth_at(pixel);
	if (depth <= 0.0) discard;
#ifdef CONTACT_MSAA
	vec2 extent = vec2(textureSize(contact_depth));
#else
	vec2 extent = vec2(textureSize(contact_depth, 0));
#endif
	vec3 surface = view_at(gl_FragCoord.xy / extent, depth);
	if (-surface.z >= CONTACT_END_M) discard;
	float fade = 1.0 - smoothstep(CONTACT_FADE_M, CONTACT_END_M, -surface.z);
	float occlusion = fade * trace_contact(surface, extent) * sun_view_strength.w;
	if (occlusion == 0.0) discard;
	contact_mask = vec4(0.0, 0.0, 0.0, occlusion);
}
