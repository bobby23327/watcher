shader_type spatial;

varying vec3 hull_position;

void vertex() {
    hull_position = VERTEX;
}

void fragment() {
    vec3 bottom = vec3(0.026, 0.067, 0.069);
    vec3 enamel = vec3(0.224, 0.053, 0.034);
    vec3 rub_rail = vec3(0.24, 0.22, 0.16);
    float broadside = smoothstep(-0.09, 0.03, hull_position.y);
    float stripe_center = 0.58 + clamp(abs(hull_position.z) - 1.3, 0.0, 1.7) * 0.065;
    float stripe_distance = abs(hull_position.y - stripe_center);
    float stripe = 1.0 - smoothstep(0.016, 0.028, stripe_distance);
    float panel_tone = 0.94 + 0.06 * sin(hull_position.z * 2.6 + hull_position.y * 19.0);
    ALBEDO = mix(mix(bottom, enamel, broadside), rub_rail, stripe) * panel_tone;
    ROUGHNESS = mix(0.48, 0.72, stripe);
    METALLIC = 0.23 * (1.0 - stripe);
}
