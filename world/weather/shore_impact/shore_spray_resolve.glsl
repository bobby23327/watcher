#[compute]
#version 450

layout(local_size_x = 8, local_size_y = 8) in;
layout(set = 0, binding = 0) uniform sampler2D spray_color;
layout(set = 0, binding = 1) uniform sampler2D spray_depth;
layout(set = 0, binding = 2) uniform sampler2D scene_depth;
layout(rgba16f, set = 0, binding = 3) uniform image2D scene_color;
layout(push_constant, std430) uniform Camera { vec4 inverse_z; } camera;

const float CONTACT_FADE_M = 0.26;

vec4 eye_distance(vec4 depth) {
    return -(camera.inverse_z.x * depth + camera.inverse_z.y) / (camera.inverse_z.z * depth + camera.inverse_z.w);
}

vec4 filtered_spray(vec2 uv, vec4 fades) {
    if (all(equal(fades, vec4(1.0)))) return textureLod(spray_color, uv, 0.0);
    ivec2 size = textureSize(spray_color, 0);
    vec2 center = uv * vec2(size) - 0.5;
    ivec2 pixel = ivec2(floor(center));
    vec2 f = fract(center);
    vec4 weights = vec4((1.0-f.x)*(1.0-f.y), f.x*(1.0-f.y), (1.0-f.x)*f.y, f.x*f.y) * fades;
    // An occluded sample represents zero coverage; renormalizing the other weights would widen bright silhouettes.
    return weights.x * texelFetch(spray_color, clamp(pixel, ivec2(0), size-1), 0)
         + weights.y * texelFetch(spray_color, clamp(pixel+ivec2(1,0), ivec2(0), size-1), 0)
         + weights.z * texelFetch(spray_color, clamp(pixel+ivec2(0,1), ivec2(0), size-1), 0)
         + weights.w * texelFetch(spray_color, clamp(pixel+ivec2(1,1), ivec2(0), size-1), 0);
}

void main() {
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    ivec2 size = imageSize(scene_color);
    if (any(greaterThanEqual(pixel, size))) return;
    vec2 uv = (vec2(pixel) + 0.5) / vec2(size);
    vec4 taps = textureGather(spray_depth, uv, 0).wzxy;
    if (all(equal(taps, vec4(0.0)))) return;
    float opaque = texelFetch(scene_depth, pixel, 0).r;
    if (all(lessThanEqual(taps, vec4(opaque)))) return;
    vec4 gap = eye_distance(vec4(opaque)) - eye_distance(taps);
    // The capture stores exact zero premultiplied color for the clear depth.
    vec4 fades = mix(smoothstep(vec4(0.0), vec4(CONTACT_FADE_M), gap), vec4(1.0), equal(taps, vec4(0.0)));
    vec4 spray = filtered_spray(uv, fades);
    vec4 scene = imageLoad(scene_color, pixel);
    imageStore(scene_color, pixel, spray + (1.0 - spray.a) * scene);
}
