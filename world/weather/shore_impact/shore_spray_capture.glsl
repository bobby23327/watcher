#[versions]
plain = "";
mist = "#define COASTAL_FROXEL_MIST";

#[compute]
#version 450
VERSION_DEFINES

layout(local_size_x = 8, local_size_y = 8) in;
layout(set = 0, binding = 0) uniform sampler2D spray_color;
layout(set = 0, binding = 1) uniform sampler2D spray_depth;
layout(rgba16f, set = 0, binding = 2) uniform writeonly image2D saved_color;
layout(r32f, set = 0, binding = 3) uniform writeonly image2D saved_depth;

#ifdef COASTAL_FROXEL_MIST
layout(set = 0, binding = 4) uniform sampler3D shore_mist;
layout(push_constant, std430) uniform View {
    mat4 grid_from_clip;
    vec4 grid_meters_and_water;
    vec4 sky_fill;
} view;

const float MAX_FRONT_PATH_M = 32.0;
const float AVERAGE_BILLOW_COVERAGE = 0.54;
const vec3 PATH_TAPS = vec3(0.18, 0.5, 0.82);

vec3 mist_uv(vec2 ndc, float depth) {
    vec4 grid = view.grid_from_clip * vec4(ndc, depth, 1.0);
    return grid.xyz / grid.w;
}

vec2 mist_span(vec3 origin, vec3 ray) {
    vec3 inv = mix(vec3(-1.0), vec3(1.0), greaterThanEqual(ray, vec3(0.0))) / max(abs(ray), vec3(0.00001));
    vec3 first = (vec3(0.0, view.grid_meters_and_water.w, 0.0) - origin) * inv;
    vec3 last = (vec3(1.0) - origin) * inv;
    vec3 lo = min(first, last), hi = max(first, last);
    return vec2(max(0.0, max(max(lo.x, lo.y), lo.z)), min(1.0, min(min(hi.x, hi.y), hi.z)));
}

vec4 transmit_spray(vec4 color, vec2 ndc, float depth) {
    vec3 origin = mist_uv(ndc, 1.0);
    vec3 ray = mist_uv(ndc, depth) - origin;
    vec2 span = mist_span(origin, ray);
    if (span.y <= span.x) return color;
    float metres = length(ray * view.grid_meters_and_water.xyz);
    float path = min(MAX_FRONT_PATH_M, (span.y - span.x) * metres);
    if (path <= 0.0) return color;
    vec3 sample_m = span.y - path / metres * PATH_TAPS;
    float sum = textureLod(shore_mist, origin + sample_m.x * ray, 0.0).r
        + textureLod(shore_mist, origin + sample_m.y * ray, 0.0).r
        + textureLod(shore_mist, origin + sample_m.z * ray, 0.0).r;
    float transmittance = exp(-path * sum * (AVERAGE_BILLOW_COVERAGE / 3.0));
    // Match the foreground extinction of the already fogged main view at the spray depth.
    color.rgb = mix(view.sky_fill.rgb * (0.5 * color.a), color.rgb, transmittance);
    return color;
}
#endif

void main() {
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    ivec2 size = imageSize(saved_color);
    if (any(greaterThanEqual(pixel, size))) return;
    float depth = texelFetch(spray_depth, pixel, 0).r;
    // The transparent world clear may still carry a background RGB in the HDR attachment.
    vec4 color = depth > 0.0 ? texelFetch(spray_color, pixel, 0) : vec4(0.0);
#ifdef COASTAL_FROXEL_MIST
    if (depth > 0.0) color = transmit_spray(color, (vec2(pixel) + 0.5) * 2.0 / vec2(size) - 1.0, depth);
#endif
    imageStore(saved_color, pixel, color);
    imageStore(saved_depth, pixel, vec4(depth));
}
