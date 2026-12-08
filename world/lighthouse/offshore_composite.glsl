#[compute]
#version 450
#include "res://world/lighthouse/offshore_camera.gdshaderinc"
layout(local_size_x=8, local_size_y=8) in;
layout(set=0,binding=0) uniform sampler2D scene_depth;
layout(set=0,binding=1) uniform sampler2D shaft;
layout(set=0,binding=2,rgba16f) uniform image2D scene_color;

const float REVERSE_DEPTH_SCALE = 1024.0;
const float RELATIVE_DEPTH_TOLERANCE = 0.035;
const float MIN_DEPTH_TOLERANCE = 0.0001;
const float MIN_SAMPLE_SUPPORT = 0.25;

vec2 upsample_scatter(ivec2 pixel, int divisor, ivec2 start, ivec2 end) {
	float depth = texelFetch(scene_depth, pixel, 0).r * REVERSE_DEPTH_SCALE;
	vec2 position = vec2(pixel - divisor / 2) / float(divisor);
	ivec2 base = ivec2(floor(position));
	vec2 fraction = fract(position);
	vec2 scatter = vec2(0.0);
	float support = 0.0;
	for (int i = 0; i < 4; ++i) {
		ivec2 offset = ivec2(i & 1, i >> 1);
		vec3 tap = texelFetch(shaft, clamp(base + offset, start, end - 1) - start, 0).rgb;
		vec2 bilinear = mix(1.0 - fraction, fraction, vec2(offset));
		float edge = abs(depth - tap.z) / max(MIN_DEPTH_TOLERANCE, RELATIVE_DEPTH_TOLERANCE * depth);
		float weight = bilinear.x * bilinear.y / (1.0 + edge * edge);
		scatter += tap.xy * weight;
		support += weight;
	}
	return scatter / max(MIN_SAMPLE_SUPPORT, support);
}

vec3 shaft_color(vec2 scatter, vec3 tint) {
	vec3 relative = tint / max(0.0001, tint.r);
	float amber = smoothstep(0.25, 0.58, relative.g) * (1.0 - smoothstep(0.48, 0.80, relative.b));
	vec3 core = mix(tint, tint.r * vec3(1.0, 0.88, 0.72), 0.70 * amber);
	vec3 veil = tint * mix(vec3(1.0), vec3(1.0, 0.67, 0.42), amber);
	return core * scatter.x + veil * scatter.y;
}

void main() {
	int divisor = int(beam.radiance.w);
	ivec2 start = ivec2(beam.region.xy);
	ivec2 end = ivec2(beam.region.zw);
	ivec2 pixel = ivec2(gl_GlobalInvocationID.xy) + start * divisor;
	if (any(greaterThanEqual(pixel, min(end * divisor, imageSize(scene_color))))) return;
	vec2 scatter = upsample_scatter(pixel, divisor, start, end);
	if (all(equal(scatter, vec2(0.0)))) return;
	vec4 color = imageLoad(scene_color, pixel);
	imageStore(scene_color, pixel, color + vec4(shaft_color(scatter, beam.radiance.rgb), 0.0));
}
