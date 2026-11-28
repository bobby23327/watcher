uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear_mipmap;
const float WATER_FRESNEL_F0 = 0.0204;

vec3 refracted_bundle(vec2 uv, vec2 pixel, float diameter) {
    float lod = max(0.0, log2(diameter) - 0.75);
    vec2 spread = pixel * (diameter - 1.0) * 0.30;
    vec2 a = vec2(0.87, 0.50) * spread;
    vec2 b = vec2(-0.50, 0.87) * spread;
    vec3 ring = textureLod(scene, uv + a, lod).rgb + textureLod(scene, uv - a, lod).rgb
              + textureLod(scene, uv + b, lod).rgb + textureLod(scene, uv - b, lod).rgb;
    return 0.25 * textureLod(scene, uv, lod).rgb + 0.1875 * ring;
}

// A small convex water surface can image a much wider patch of scenery than its footprint.
vec3 water_light(vec2 uv, vec2 n, float thickness, vec2 pixel, float defocus, float hit, float coverage) {
    vec2 metric = vec2(pixel.x / pixel.y, 1.0);
    float slope = min(length(n), 1.0);
    float view = sqrt(max(0.0, 1.0 - slope * slope));
    // The bent bundle of rays broadens on impact. Filter it at its projected pixel diameter.
    float depth = thickness * coverage;
    vec2 sample_uv = uv - n * metric * depth / (0.58 + 0.42 * view);
    float diameter = 1.0 + (depth * defocus * mix(0.14, 0.38, slope) + hit * 0.012) / pixel.y;
    vec3 through = refracted_bundle(sample_uv, pixel, diameter);
    float shoulder = smoothstep(0.30, 0.92, slope);
    vec2 mirror_ray = vec2(0.0, -0.20) + n * (0.32 + 0.28 * view);
    vec3 reflection = textureLod(scene, uv + mirror_ray * metric, log2(diameter) + 0.65).rgb;
    float fresnel = WATER_FRESNEL_F0 + (1.0 - WATER_FRESNEL_F0) * pow(1.0 - view, 5.0);
    float reflected = smoothstep(0.0, 0.70, coverage) * mix(fresnel, 0.85, 0.46 * shoulder);
    float skylight = dot(n, vec2(-0.28, -0.96));
    // A raised meniscus has a shaded lower lip and gathers broad sky reflections on the opposite shoulder.
    vec3 lip = reflection * (1.0 + 0.72 * max(skylight, 0.0));
    through *= 1.0 - 0.48 * coverage * shoulder * max(-skylight, 0.0);
    return mix(through, lip, reflected);
}
