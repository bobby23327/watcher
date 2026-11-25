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
layout(push_constant, std430) uniform Camera { float inv_w_scale, inv_w_bias, contact_over_determinant, samples; } camera;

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

float inv_w(float depth) {
    return fma(depth, camera.inv_w_scale, camera.inv_w_bias);
}

bool fully_visible(float scene, vec4 taps) {
    // Empty contributors carry zero premultiplied color and can be placed at the near clip for this test.
    vec4 occupied = mix(taps, vec4(1.0), equal(taps, vec4(0.0)));
    float back = min(min(occupied.x, occupied.y), min(occupied.z, occupied.w));
    return back - scene >= camera.contact_over_determinant * inv_w(scene) * inv_w(back);
}

vec4 visibility(float scene, vec4 taps) {
    // Subtracting two reconstructed distances loses precision far from the eye. Their rational difference
    // reduces to determinant * (tap - scene) / (w(scene) * w(tap)), even for orthographic projections.
    float scale = camera.contact_over_determinant * inv_w(scene);
    if (scale == 0.0) return vec4(1.0);
    vec4 occupied = mix(taps, vec4(1.0), equal(taps, vec4(0.0)));
    vec4 gap = (occupied - scene) / (scale * fma(occupied, vec4(camera.inv_w_scale), vec4(camera.inv_w_bias)));
    return smoothstep(vec4(0.0), vec4(1.0), gap);
}

vec4 over(vec4 spray, vec4 scene) {
    return spray + (1.0 - spray.a) * scene;
}

#ifdef MULTISAMPLED
void resolve_samples(ivec2 pixel, vec2 uv, vec4 taps) {
    int count = int(camera.samples);
    vec2 first = vec2(texelFetch(scene_depth, pixel, 0).r, texelFetch(scene_depth, pixel, 1).r);
    float nearest_depth = max(first.x, first.y), farthest_depth = min(first.x, first.y);
    for (int i = 2; i < count; i++) {
        float d = texelFetch(scene_depth, pixel, i).r;
        nearest_depth = max(nearest_depth, d);
        farthest_depth = min(farthest_depth, d);
    }
    if (all(lessThanEqual(taps, vec4(farthest_depth)))) return;
    if (fully_visible(nearest_depth, taps)) {
        imageStore(scene_color, pixel, over(textureLod(spray_color, uv, 0.0), imageLoad(scene_color, pixel)));
        return;
    }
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
    vec4 spray = fully_visible(opaque, taps) ? textureLod(spray_color, uv, 0.0) : filtered_spray(uv, visibility(opaque, taps));
    imageStore(scene_color, pixel, over(spray, imageLoad(scene_color, pixel)));
#endif
}
