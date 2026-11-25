shader_type spatial;
render_mode cull_disabled;
#include "res://world/island/rope_bridge/bridge_frame.gdshaderinc"

uniform bool ribbon_detail = true;
varying float fabric_seed;

vec3 ribbon_position(float u, float v, vec3 spine, vec3 crossbar, float stretch, float phase) {
    vec3 sewn_edge = normalize(bridge_run);
    crossbar = normalize(mix(sewn_edge, crossbar, smoothstep(0.0, 0.28, v)));
    vec3 normal = normalize(cross(crossbar, spine));
    float envelope = pow(v, 1.6);
    float main_wave = phase - 7.0 * v;
    float flick = envelope * stretch * 0.13 * sin(main_wave);
    float twist = ribbon_detail ? envelope * stretch * 0.65 * sin(phase * 1.7 - 10.5 * v + PI * 0.5) : 0.0;
    if (ribbon_detail) {
        flick += 0.025 * pow(stretch, 2.0) * smoothstep(0.55, 1.0, v) *
            sin(phase * 4.3 - 29.0 * v);
    }
    float edge = (u - 0.5) * mix(0.18, 0.095, smoothstep(0.56, 1.0, v));
    return spine * v + edge * (crossbar * cos(twist) + normal * sin(twist))
        + normal * flick + crossbar * (twist * 0.048);
}

void vertex() {
    float speed = length(bridge_airflow);
    float lift = smoothstep(0.0, 16.0, speed);
    vec3 heading = speed > 0.01 ? bridge_airflow / speed : normalize(bridge_run);
    vec3 axis = normalize(mix(-bridge_up, normalize(heading - bridge_up * 0.15), lift));
    vec3 reference = normalize(bridge_run);
    vec3 width_axis = cross(axis, reference);
    if (length(width_axis) < 0.10) {
        width_axis = cross(axis, bridge_side);
    }
    width_axis = normalize(width_axis);
    if (dot(width_axis, reference) < 0.0) width_axis = -width_axis;
    float along = UV.y;
    float across = UV.x;
    fabric_seed = INSTANCE_CUSTOM.w;
    float phase = bridge_phase * mix(0.85, 1.15, fabric_seed) + fabric_seed * TAU;
    vec3 spine = axis * INSTANCE_CUSTOM.z;
    vec3 cloth = ribbon_position(across, along, spine, width_axis, lift, phase);
    VERTEX = bridge_mount(INSTANCE_CUSTOM.x, INSTANCE_CUSTOM.y, bridge_fittings.w - 0.02) + cloth;
    NORMAL = normalize(cross(width_axis, axis));
    if (ribbon_detail) {
        float dv = 0.0125;
        vec3 tail = ribbon_position(across, min(along + dv, 1.0), spine, width_axis, lift, phase);
        vec3 root = ribbon_position(across, max(along - dv, 0.0), spine, width_axis, lift, phase);
        vec3 edge = ribbon_position(1.0, along, spine, width_axis, lift, phase)
            - ribbon_position(0.0, along, spine, width_axis, lift, phase);
        NORMAL = normalize(cross(edge, tail - root));
    }
}

void fragment() {
    vec3 dye = mix(vec3(0.25, 0.109, 0.062), vec3(0.42, 0.31, 0.192), smoothstep(0.26, 0.72, fabric_seed));
    float selvedge = smoothstep(0.0, 0.065, min(UV.x, 1.0 - UV.x));
    float fibre = 0.91 + 0.09 * sin(UV.y * 850.0) * sin(UV.x * 97.0);
    ALBEDO = dye * fibre * mix(0.62, 1.0, selvedge);
    BACKLIGHT = dye * (0.28 + 0.29 * (1.0 - selvedge));
    ROUGHNESS = 0.89;
}
