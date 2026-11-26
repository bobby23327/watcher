const vec2 NORTH_ATLANTIC_WIND = vec2(0.809017, -0.587785);

float face_salt(vec3 n, float elevation) {
    float fetch = clamp(-dot(n.xz, NORTH_ATLANTIC_WIND), 0.0, 1.0);
    return (0.18 + 0.82 * fetch) * mix(0.40, 1.0, exp(-max(elevation, 0.0) / 14.0));
}

float runoff_from(float lateral_m, float below_m, float length_m, float width_m) {
    float reach = smoothstep(0.0, 0.035, below_m) * (1.0 - smoothstep(0.12 * length_m, length_m, below_m));
    float width = width_m * (0.46 + 0.54 * reach);
    return reach * (1.0 - smoothstep(width * 0.27, width + fwidth(lateral_m), abs(lateral_m)));
}

void scale_at_draft(float height, float grain, inout vec3 color, inout float rough) {
    float level = height + 0.055 * (grain - 0.5);
    float shell = (1.0 - smoothstep(0.045, 0.19, abs(level))) * smoothstep(0.21, 0.65, grain);
    float salts = 1.0 - smoothstep(0.02, 0.095, abs(level - 0.25));
    color = mix(color, vec3(0.024, 0.052, 0.035), 0.65 * (1.0 - smoothstep(-0.22, 0.02, level)));
    color = mix(color, vec3(0.42, 0.40, 0.32), 0.82 * shell);
    color = mix(color, vec3(0.52, 0.51, 0.43), 0.5 * salts * grain);
    rough = mix(rough, 0.83, max(shell, salts * grain));
}

void walked_planks(float lane, float fibre, inout vec3 color, inout float rough) {
    color = mix(color, vec3(0.041, 0.065, 0.031), (1.0 - lane) * smoothstep(0.18, 0.72, fibre) * 0.70);
    rough = mix(rough, min(0.46, rough), lane);
}
