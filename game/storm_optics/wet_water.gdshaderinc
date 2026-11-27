uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear_mipmap;
const float WATER_FRESNEL_F0 = 0.0204;

// A small convex water surface can image a much wider patch of scenery than its footprint.
vec3 water_light(vec2 uv, vec2 n, float thickness, vec2 pixel, float defocus, float hit) {
    vec2 metric = vec2(pixel.x / pixel.y, 1.0);
    float slope = min(length(n), 1.0);
    float view = sqrt(max(0.0, 1.0 - slope * slope));
    // The bent bundle of rays broadens on impact. Filter it at its projected pixel diameter.
    vec2 sample_uv = uv - n * metric * thickness / (0.58 + 0.42 * view);
    float diameter = (thickness * defocus * 0.11 + hit * 0.009) / pixel.y;
    float lod = log2(max(1.0, diameter));
    vec3 through = textureLod(scene, sample_uv, lod).rgb;
    float shoulder = smoothstep(0.40, 0.98, slope);
    vec2 mirror_ray = vec2(0.0, -0.20) + n * (0.32 + 0.28 * view);
    vec3 reflection = textureLod(scene, uv + mirror_ray * metric, lod + 0.65).rgb;
    float fresnel = WATER_FRESNEL_F0 + (1.0 - WATER_FRESNEL_F0) * pow(1.0 - view, 5.0);
    float reflected = mix(fresnel, 0.85, 0.36 * shoulder);
    float skylight = dot(n, vec2(-0.28, -0.96));
    // A raised meniscus has a shaded lower lip and gathers broad sky reflections on the opposite shoulder.
    vec3 lip = reflection * (1.0 + 0.72 * max(skylight, 0.0));
    through *= 1.0 - 0.48 * shoulder * max(-skylight, 0.0);
    return mix(through, lip, reflected);
}
