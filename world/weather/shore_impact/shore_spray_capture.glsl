#[compute]
#version 450

layout(local_size_x = 8, local_size_y = 8) in;
layout(set = 0, binding = 0) uniform sampler2D spray_color;
layout(set = 0, binding = 1) uniform sampler2D spray_depth;
layout(rgba16f, set = 0, binding = 2) uniform writeonly image2D saved_color;
layout(r32f, set = 0, binding = 3) uniform writeonly image2D saved_depth;

void main() {
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    if (any(greaterThanEqual(pixel, imageSize(saved_color)))) return;
    float depth = texelFetch(spray_depth, pixel, 0).r;
    // The transparent world clear may still carry a background RGB in the HDR attachment.
    vec4 color = depth > 0.0 ? texelFetch(spray_color, pixel, 0) : vec4(0.0);
    imageStore(saved_color, pixel, color);
    imageStore(saved_depth, pixel, vec4(depth));
}
