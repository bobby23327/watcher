#[compute]
#version 450
layout(local_size_x = 8, local_size_y = 8) in;
layout(set = 0, binding = 0) uniform sampler2D source_depth;
layout(r16f, set = 0, binding = 1) uniform writeonly image2D updated_layer;
layout(r16f, set = 0, binding = 2) uniform readonly image2D cached_layer;
layout(r16f, set = 0, binding = 3) uniform writeonly image2D rain_depth;

void main() {
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    float depth = texelFetch(source_depth, pixel, 0).r;
    imageStore(updated_layer, pixel, vec4(depth));
    // Reverse Z. Both callbacks merge with the other layer, so their render order is immaterial.
    imageStore(rain_depth, pixel, vec4(max(depth, imageLoad(cached_layer, pixel).r)));
}
