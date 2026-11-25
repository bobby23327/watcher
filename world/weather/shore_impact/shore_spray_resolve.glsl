#[versions]
single = "";
msaa = "#define MULTISAMPLED";

#[compute]
#version 450
VERSION_DEFINES
#ifdef MULTISAMPLED
#extension GL_EXT_samplerless_texture_functions : require
#endif

layout(local_size_x = 8, local_size_y = 8) in;
layout(set = 0, binding = 0) uniform sampler2D spray_color;
layout(set = 0, binding = 1) uniform sampler2D spray_depth;
#ifdef MULTISAMPLED
layout(set = 0, binding = 2) uniform texture2DMS scene_depth;
layout(set = 0, binding = 4) uniform texture2DMS scene_samples;
#else
layout(set = 0, binding = 2) uniform sampler2D scene_depth;
#endif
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

vec4 visibility(float scene, vec4 taps) {
    vec4 gap = eye_distance(vec4(scene)) - eye_distance(taps);
    // The capture stores exact zero premultiplied color for the clear depth.
    return mix(smoothstep(vec4(0.0), vec4(CONTACT_FADE_M), gap), vec4(1.0), equal(taps, vec4(0.0)));
}

vec4 over(vec4 spray, vec4 scene) {
    return spray + (1.0 - spray.a) * scene;
}

#ifdef MULTISAMPLED
void resolve_samples(ivec2 pixel, vec2 uv, vec4 taps) {
    int count = textureSamples(scene_depth);
    float nearest_depth = texelFetch(scene_depth, pixel, 0).r;
    float farthest_depth = nearest_depth;
    for (int i = 1; i < count; i++) {
        float d = texelFetch(scene_depth, pixel, i).r;
        nearest_depth = max(nearest_depth, d);
        farthest_depth = min(farthest_depth, d);
    }
    if (all(lessThanEqual(taps, vec4(farthest_depth)))) return;
    vec4 front = visibility(nearest_depth, taps);
    if (all(equal(front, visibility(farthest_depth, taps)))) {
        imageStore(scene_color, pixel, over(filtered_spray(uv, front), imageLoad(scene_color, pixel)));
        return;
    }
    // Mixed-coverage edges retain the original color of each hidden foreground sample.
    vec4 result = vec4(0.0);
    for (int i = 0; i < count; i++) {
        vec4 fade = visibility(texelFetch(scene_depth, pixel, i).r, taps);
        result += over(filtered_spray(uv, fade), texelFetch(scene_samples, pixel, i));
    }
    imageStore(scene_color, pixel, result / float(count));
}
#endif

void main() {
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    ivec2 size = imageSize(scene_color);
    if (any(greaterThanEqual(pixel, size))) return;
    vec2 uv = (vec2(pixel) + 0.5) / vec2(size);
    vec4 taps = textureGather(spray_depth, uv, 0).wzxy;
    if (all(equal(taps, vec4(0.0)))) return;
#ifdef MULTISAMPLED
    resolve_samples(pixel, uv, taps);
#else
    float opaque = texelFetch(scene_depth, pixel, 0).r;
    if (all(lessThanEqual(taps, vec4(opaque)))) return;
    imageStore(scene_color, pixel, over(filtered_spray(uv, visibility(opaque, taps)), imageLoad(scene_color, pixel)));
#endif
}
