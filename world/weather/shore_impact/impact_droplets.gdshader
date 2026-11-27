shader_type spatial;
render_mode cull_disabled, skip_vertex_transform, depth_draw_never;

const vec2 SHUTTER_S = vec2(0.009, 0.015);
const float MAX_TRAIL_M = 0.16;
const float MIN_FILTER_PX = 1.15;
varying flat vec2 streak_axis;
varying flat float coverage;

void vertex() {
    vec2 motion = (mat3(MODELVIEW_MATRIX) * INSTANCE_CUSTOM.xyz).xy;
    float speed = length(motion);
    streak_axis = speed > 0.001 ? motion / speed : vec2(0.0, 1.0);
    vec2 across = vec2(streak_axis.y, -streak_axis.x);
    float diameter = INSTANCE_CUSTOM.w;
    bool filament = COLOR.b > 0.25 && COLOR.b < 0.75;
    float thread = filament ? diameter * mix(3.7, 5.2, COLOR.g) : 0.0;
    float trail = min(speed * mix(SHUTTER_S.x, SHUTTER_S.y, COLOR.b), MAX_TRAIL_M);
    vec2 size_m = vec2(diameter, diameter + trail + thread);
    vec4 center = MODELVIEW_MATRIX[3];
    vec4 clip = PROJECTION_MATRIX * center;
    float pixel_m = 2.0 * abs(clip.w) / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
    vec2 filtered = diameter > 0.0 ? max(size_m, vec2(MIN_FILTER_PX * pixel_m)) : vec2(0.0);
    // Enlarge the sampling footprint of a subpixel bead while conserving its projected water coverage.
    coverage = size_m.x * size_m.y / max(0.000001, filtered.x * filtered.y);
    vec2 patch = across * (VERTEX.x * filtered.x) + streak_axis * (VERTEX.y * filtered.y);
    VERTEX = center.xyz + vec3(patch, 0.0);
    NORMAL = vec3(0.0, 0.0, 1.0);
}

float ligament_edge(vec2 p, float breakup) {
    // Surface tension thins the moving neck before its leading bead and smaller satellite separate.
    vec2 leading = (p - vec2(0.0, -0.47)) / vec2(0.80, 0.32);
    vec2 satellite = (p - vec2(0.06 * breakup, 0.55)) / vec2(0.56, 0.24);
    float beads = min(length(leading), length(satellite)) - 1.0;
    float neck = length(vec2(p.x / 0.51, p.y / 0.76)) - (1.0 - 1.4 * breakup);
    return min(beads, neck);
}

void fragment() {
    vec2 q = UV * 2.0 - 1.0;
    bool filament = COLOR.b > 0.25 && COLOR.b < 0.75;
    float edge = filament ? ligament_edge(q, COLOR.g) : length(q) - 0.96;
    float aa = clamp(0.65 * fwidth(edge), 0.06, 0.70);
    ALPHA = COLOR.a * coverage * (1.0 - smoothstep(-aa, aa, edge));
    if (ALPHA < 0.008) discard;
    vec2 across = vec2(streak_axis.y, -streak_axis.x);
    vec2 facet = vec2(sin(TAU * COLOR.r), cos(TAU * COLOR.r)) * 0.27;
    vec2 tilt = 0.67 * q.x * across - 0.29 * q.y * streak_axis + facet;
    NORMAL = normalize(vec3(tilt, 0.8));
    ALBEDO = mix(vec3(0.55, 0.71, 0.72), vec3(0.84, 0.91, 0.92), COLOR.b);
    ROUGHNESS = mix(0.10, 0.24, COLOR.b);
    SPECULAR = 0.92;
}
