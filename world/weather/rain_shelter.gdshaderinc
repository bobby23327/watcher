const int MAX_RAIN_SHELTERS = 16;
uniform int shelter_count = 0;
uniform vec4 shelter_cylinders[MAX_RAIN_SHELTERS];
uniform float shelter_heights[MAX_RAIN_SHELTERS];

float exposed_rain(vec3 world) {
    float exposure = 1.0;
    for (int i = 0; i < shelter_count; ++i) {
        vec4 cylinder = shelter_cylinders[i];
        vec3 local = world - cylinder.xyz;
        float inside = (1.0 - smoothstep(cylinder.w - 0.08, cylinder.w + 0.08, length(local.xz)))
            * step(-0.1, local.y) * (1.0 - smoothstep(shelter_heights[i], shelter_heights[i] + 0.2, local.y));
        exposure = min(exposure, 1.0 - inside);
    }
    return exposure;
}
