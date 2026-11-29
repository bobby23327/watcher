#[compute]
#version 450

layout(local_size_x = 8, local_size_y = 8) in;
layout(set = 0, binding = 0) uniform sampler2D snapshots;
layout(rgba32f, set = 0, binding = 1) uniform writeonly image2D resolved;
layout(push_constant, std430) uniform Parameters {
    float weight;
} frame;

void main() {
    ivec2 cell = ivec2(gl_GlobalInvocationID.xy);
    ivec2 size = imageSize(resolved);
    if (any(greaterThanEqual(cell, size))) return;
    vec4 earlier = texelFetch(snapshots, cell, 0);
    vec4 later = texelFetch(snapshots, cell + ivec2(0, size.y), 0);
    imageStore(resolved, cell, mix(earlier, later, frame.weight));
}
