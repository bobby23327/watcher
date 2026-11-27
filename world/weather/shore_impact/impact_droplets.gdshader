shader_type spatial;
render_mode cull_disabled, skip_vertex_transform, depth_draw_never;

const float SHUTTER_S = 0.015;
const float MAX_TRAIL_M = 0.17;
varying flat vec2 streak_axis;
varying flat vec2 facet_tilt;

void vertex() {
    vec2 motion = (mat3(MODELVIEW_MATRIX) * INSTANCE_CUSTOM.xyz).xy;
    float speed = length(motion);
    streak_axis = speed > 0.001 ? motion / speed : vec2(0.0, 1.0);
    vec2 across = vec2(streak_axis.y, -streak_axis.x);
    float diameter = INSTANCE_CUSTOM.w;
    float trail = min(speed * SHUTTER_S, MAX_TRAIL_M);
    vec2 patch = across * (VERTEX.x * diameter) + streak_axis * (VERTEX.y * (diameter + trail));
    VERTEX = MODELVIEW_MATRIX[3].xyz + vec3(patch, 0.0);
    facet_tilt = (COLOR.rg - 0.5) * 0.48;
    NORMAL = vec3(0.0, 0.0, 1.0);
}

void fragment() {
    vec2 q = UV * 2.0 - 1.0;
    float edge = dot(q, q);
    float aa = clamp(fwidth(edge), 0.09, 0.65);
    ALPHA = COLOR.a * (1.0 - smoothstep(0.92 - aa, 0.92 + aa, edge));
    if (ALPHA < 0.008) discard;
    vec2 across = vec2(streak_axis.y, -streak_axis.x);
    vec2 tilt = 0.62 * q.x * across - 0.27 * q.y * streak_axis + facet_tilt;
    NORMAL = normalize(vec3(tilt, 0.8));
    ALBEDO = mix(vec3(0.48, 0.65, 0.67), vec3(0.83, 0.90, 0.91), COLOR.b);
    ROUGHNESS = mix(0.10, 0.27, COLOR.g);
    SPECULAR = 0.9;
}