#[compute]
#version 450
#include "res://world/lighthouse/offshore_camera.gdshaderinc"
layout(local_size_x=8, local_size_y=8) in;
layout(set=0,binding=0) uniform sampler2D input_light;
layout(set=0,binding=1) uniform sampler2D scene_depth;
layout(set=0,binding=2,rg32f) uniform writeonly image2D output_light;
layout(push_constant) uniform Filter { int stage; } filter_pass;

float highlight(vec2 uv, vec2 size) {
	vec2 full = vec2(textureSize(input_light,0));
	vec2 delta = (uv - beam.pupil.xy) * size;
	if (dot(delta,delta) > 6.25) return 0.0;
	float depth = textureLod(scene_depth, beam.pupil.xy, 0).r;
	if (depth > beam.pupil.z * 1.015 + 0.00001) return 0.0;
	vec2 center = clamp(beam.pupil.xy, uv-0.5/size, uv+0.5/size);
	float peak = 0.0;
	for (int i=0; i<5; ++i) {
		vec2 offset = vec2((i==1?1:0)-(i==2?1:0),(i==3?1:0)-(i==4?1:0));
		vec3 light = textureLod(input_light,center+offset/full,0).rgb;
		peak = max(peak,dot(light, vec3(0.2126,0.7152,0.0722)));
	}
	return min(peak-8.0,24.0) * beam.pupil.w;
}

void main() {
	ivec2 px = ivec2(gl_GlobalInvocationID.xy);
	ivec2 size = imageSize(output_light);
	if (any(greaterThanEqual(px,size))) return;
	vec2 grid = ceil(vec2(textureSize(scene_depth,0))/8.0);
	ivec2 source = ivec2(floor(beam.pupil.xy*grid));
	vec2 uv = (vec2(source + px - size/2)+0.5)/grid;
	float light = 0.0;
	// The unused corner holds (last visible exposure, wall-clock seconds) for this eye.
	if (all(equal(px,ivec2(0)))) {
		if (filter_pass.stage == -2 || filter_pass.stage == 1) imageStore(output_light,px,vec4(0));
		if (filter_pass.stage == 2) {
			float exposed = texelFetch(input_light,size/2,0).r;
			if (exposed > 0.01) imageStore(output_light,px,vec4(min(1.0,exposed*0.2),beam.motion.y,0,0));
		}
		return;
	}
	if (filter_pass.stage <= 0) light = max(0.0, highlight(uv,grid));
	else {
		ivec2 axis = filter_pass.stage == 1 ? ivec2(1,0) : ivec2(0,1);
		for (int i=-8; i<=8; ++i) {
			ivec2 tap = clamp(px+axis*i,ivec2(0),size-1);
			float gain = i==0 ? 0.75 : 0.13*exp(-0.34*abs(float(i)));
			if (all(greaterThan(tap,ivec2(0)))) light += gain*texelFetch(input_light,tap,0).r;
		}
	}
	imageStore(output_light, px, vec4(light));
}
