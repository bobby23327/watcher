shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never;

uniform vec2 wind;
uniform float fall_speed = 14.0;
varying flat float part;
varying flat float strength;

void vertex() {
    part = UV2.x;
    float age = INSTANCE_CUSTOM.r - 0.025;
    float wood = INSTANCE_CUSTOM.g, seed = INSTANCE_CUSTOM.b;
    vec3 origin = MODEL_MATRIX[3].xyz;
    vec3 across = normalize(MODEL_MATRIX[0].xyz), up = normalize(MODEL_MATRIX[1].xyz);
    vec3 along = normalize(MODEL_MATRIX[2].xyz);
    vec3 offset = vec3(0.0);
    vec2 size_m = vec2(0.0);
    vec2 corner = VERTEX.xy;
    strength = 0.0;
    if (part < 0.5) {
        vec3 fall = vec3(wind.x, -fall_speed, wind.y);
        offset = fall * min(age, 0.0);
        vec2 tip = (mat3(VIEW_MATRIX) * fall).xy;
        vec2 axis = tip / max(length(tip), 0.001);
        corner = vec2(-axis.y, axis.x) * VERTEX.x * 0.007 + axis * VERTEX.y * 0.056;
        size_m = vec2(1.0);
        strength = age < 0.0 ? 0.52 : 0.0;
    } else if (part < 1.5) {
        float t = clamp(age / 0.105, 0.0, 1.0);
        float radius = mix(0.012, 0.058, t) * mix(1.0, 0.65, wood);
        float a = seed * TAU;
        vec2 rim = mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a))) * VERTEX.xz;
        float lift = VERTEX.y * (4.0 * t * (1.0 - t)) * mix(0.034, 0.016, wood);
        offset = (across * rim.x + along * rim.y * mix(1.0, 0.60, wood)) * radius + up * (lift + 0.002);
        strength = age >= 0.0 ? (1.0 - t) * 0.70 : 0.0;
    } else {
        float angle = TAU * fract(seed + part * 0.382 + 0.08 * sin(seed * 35.0 + part));
        float flight = mix(0.16, 0.24, fract(seed * 17.3 + part * 0.37)) * mix(1.0, 0.68, wood);
        float t = clamp(age / flight, 0.0, 1.0);
        vec3 radial = across * cos(angle) + along * sin(angle) * mix(1.0, 0.45, wood);
        offset = radial * (0.012 + t * 0.11) + up * (4.0 * t * (1.0-t) * (1.22 * flight * flight) + 0.004);
        size_m = vec2(0.013, 0.020) * mix(0.75, 1.4, fract(seed * 13.7 + part));
        strength = age >= 0.0 ? (1.0 - smoothstep(0.60, 1.0, t)) * 0.9 : 0.0;
    }
    vec4 point = VIEW_MATRIX * vec4(origin + offset, 1.0);
    strength *= 1.0 - smoothstep(5.0, 7.0, length(point.xyz));
    if (part > 1.5) {
        float pixel = 2.0 * abs(point.z) / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
        vec2 filtered = max(size_m, pixel * vec2(1.5, 1.7));
        strength *= sqrt((size_m.x * size_m.y) / (filtered.x * filtered.y));
        size_m = filtered;
    }
    point.xy += corner * size_m;
    VERTEX = point.xyz;
    POSITION = PROJECTION_MATRIX * point;
}

void fragment() {
    vec2 q = UV * 2.0 - 1.0;
    float radius = length(q);
    float bead = 1.0 - smoothstep(0.28, 1.0, radius);
    float thin_sheet = (0.25 + 0.70 * UV.y) * smoothstep(0.0, 0.16, min(UV.x, 1.0 - UV.x));
    ALPHA = strength * (part > 0.5 && part < 1.5 ? thin_sheet : bead);
    ALBEDO = vec3(0.51, 0.62, 0.71);
}

void light() {
    DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (LIGHT_IS_DIRECTIONAL ? 0.65 : 1.80);
}
