// Work in coast-local metres so the grain stays fixed when the voyage origin moves.
vec3 coastal_brush_point(vec3 p) {
    vec3 drift = sin(p.zxy * vec3(0.32, 0.27, 0.36) +
        1.65 * sin(p.yzx * vec3(0.17, 0.11, 0.19)));
    vec3 knots = sin(p.yzx * vec3(1.46, 1.18, 1.33) + p.xyz * vec3(0.42, 0.28, 0.35) +
        0.54 * drift);
    return p * vec3(1.09, 0.91, 1.16) + drift * vec3(0.94, 0.73, 0.86) + knots * 0.29;
}

float coastal_patina(vec3 p) {
    float stains = sin(dot(p, vec3(0.62, 0.28, 0.57)) + 1.7 * sin(dot(p, vec3(-0.31, 0.45, 0.39))));
    float wear = sin(dot(p, vec3(0.83, 0.51, -0.42)) - 0.45 * stains);
    return smoothstep(-0.64, 0.68, 0.62 * stains + 0.38 * wear);
}
