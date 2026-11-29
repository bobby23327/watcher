#[compute]
#version 450

layout(local_size_x = 8, local_size_y = 8) in;
layout(set = 0, binding = 0) uniform sampler2D source;
layout(rgba16f, set = 0, binding = 1) uniform writeonly image2D target;

layout(push_constant, std430) uniform Pass {
    ivec4 stage;
} pass;

vec4 tap(vec2 uv, vec2 step_size, vec2 offset) {
    return textureLod(source, uv + offset * step_size, 0.0);
}

vec4 downsample(vec2 uv, vec2 step_size) {
    return (4.0 * tap(uv, step_size, vec2(0.0))
        + tap(uv, step_size, vec2(-1.0, -1.0)) + tap(uv, step_size, vec2(1.0, -1.0))
        + tap(uv, step_size, vec2(-1.0, 1.0)) + tap(uv, step_size, vec2(1.0, 1.0))) / 8.0;
}

vec4 upsample(vec2 uv, vec2 step_size) {
    vec4 axes = tap(uv, step_size, vec2(-2.0, 0.0)) + tap(uv, step_size, vec2(2.0, 0.0))
        + tap(uv, step_size, vec2(0.0, -2.0)) + tap(uv, step_size, vec2(0.0, 2.0));
    vec4 corners = tap(uv, step_size, vec2(-1.0, -1.0)) + tap(uv, step_size, vec2(1.0, -1.0))
        + tap(uv, step_size, vec2(-1.0, 1.0)) + tap(uv, step_size, vec2(1.0, 1.0));
    return (axes + 2.0 * corners) / 12.0;
}

void main() {
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    ivec2 size = imageSize(target);
    if (any(greaterThanEqual(pixel, size))) return;
    vec2 uv = (vec2(pixel) + 0.5) / vec2(size);
    vec2 step_size = 0.5 / vec2(textureSize(source, 0));
    vec4 color;
    if (pass.stage.x == 0) color = texelFetch(source, pixel, 0);
    else if (pass.stage.x == 1) color = downsample(uv, step_size);
    else color = upsample(uv, step_size);
    imageStore(target, pixel, vec4(color.rgb, 1.0));
}
