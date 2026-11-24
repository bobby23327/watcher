uniform sampler2D scene : hint_screen_texture, repeat_disable, filter_linear;

// A small convex water surface can image a much wider patch of scenery than its footprint.
vec3 water_light(vec2 uv, vec2 n, float thickness, vec2 pixel, float defocus, float hit) {
    vec2 metric = vec2(pixel.x / pixel.y, 1.0);
    float slope = min(length(n), 1.0);
    vec2 sample_uv = uv - n * metric * thickness;
    // Average rays across the near water surface while the background camera stays focused at distance.
    vec2 cone = metric * thickness * defocus * 0.38;
    vec3 through = textureLod(scene, sample_uv, 0.0).rgb * 0.40;
    through += textureLod(scene, sample_uv + cone * vec2(0.85, 0.52), 0.0).rgb * 0.15;
    through += textureLod(scene, sample_uv - cone * vec2(0.85, 0.52), 0.0).rgb * 0.15;
    through += textureLod(scene, sample_uv + cone * vec2(-0.52, 0.85), 0.0).rgb * 0.15;
    through += textureLod(scene, sample_uv - cone * vec2(-0.52, 0.85), 0.0).rgb * 0.15;
    if (hit > 0.001) {
        vec2 spread = metric * min(0.0036, thickness * 0.11);
        vec3 soft = textureLod(scene, sample_uv + vec2(spread.x, 0.0), 0.0).rgb;
        soft += textureLod(scene, sample_uv - vec2(spread.x, 0.0), 0.0).rgb;
        soft += textureLod(scene, sample_uv + vec2(0.0, spread.y), 0.0).rgb;
        soft += textureLod(scene, sample_uv - vec2(0.0, spread.y), 0.0).rgb;
        through = mix(through, soft * 0.25, 0.62 * hit);
    }
    float shoulder = smoothstep(0.32, 0.97, slope);
    float facing = dot(n, vec2(-0.49, -0.87));
    vec2 mirror_ray = vec2(0.0, -0.20) + n * 0.29;
    vec3 reflection = textureLod(scene, uv + mirror_ray * metric, 0.0).rgb;
    float reflection_weight = 0.035 + 0.44 * shoulder * shoulder;
    vec3 water = mix(through, reflection, reflection_weight);
    float shadow = smoothstep(-0.05, 0.85, -facing);
    water *= 1.0 - 0.37 * shoulder * shadow;
    float crest = smoothstep(0.26, 0.88, facing) * shoulder;
    return water + reflection * (0.52 * crest);
}
