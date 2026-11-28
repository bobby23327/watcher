shader_type spatial;
#define MODEL_PAINT_OPTICAL
render_mode cull_disabled, depth_draw_never;
uniform vec4 bore;

// UV.y runs from the landward end to the seaward lip on a Godot PlaneMesh.
varying float head;
varying float aft;
void vertex() {
    float along = 3.0 - VERTEX.z;
    aft = bore.x - along;
    head = smoothstep(0.0, 0.25, aft) * (1.0 - smoothstep(0.25, bore.z, aft));
    float shore = 1.0 - smoothstep(0.38, 0.50, abs(VERTEX.x) / 3.06);
    float chop = 0.84 + 0.14 * sin(VERTEX.x * 6.5 + along * 3.1 - bore.w * 4.2);
    VERTEX.y += along * 0.016 + 0.024 + head * bore.y * shore * chop;
}
void fragment() {
    if (head < 0.015) discard;
    float eddies = sin(UV.x * 31.0 + aft * 7.0) * sin(aft * 15.0 - UV.x * 13.0 + bore.w * 2.0);
    float froth = (1.0 - smoothstep(0.20, 0.78, aft)) * smoothstep(-0.72, 0.48, eddies);
    ALBEDO = mix(vec3(0.032, 0.19, 0.16), vec3(0.77, 0.87, 0.80), froth);
    ROUGHNESS = mix(0.15, 0.72, froth);
    NORMAL = normalize(cross(dFdx(VERTEX), dFdy(VERTEX)));
    if (dot(NORMAL, VIEW) < 0.0) NORMAL *= -1.0;
    ALPHA = head * (0.54 + 0.40 * froth) * smoothstep(0.0, 0.06, min(UV.x, 1.0 - UV.x));
}
