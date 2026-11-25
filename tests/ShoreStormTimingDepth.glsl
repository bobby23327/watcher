#[compute]
#version 450

layout(local_size_x = 8, local_size_y = 8) in;
layout(set = 0, binding = 0) uniform sampler2D opaque_depth;
layout(r32f, set = 0, binding = 1) uniform writeonly image2D frozen_depth;

void main() {
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    if (all(lessThan(pixel, imageSize(frozen_depth)))) {
        imageStore(frozen_depth, pixel, vec4(texelFetch(opaque_depth, pixel, 0).r));
    }
}
