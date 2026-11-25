uniform sampler2D bridge_state : filter_nearest, repeat_disable;
uniform vec3 bridge_origin;
uniform vec3 bridge_run;
uniform vec3 bridge_side;
uniform int bridge_bays;
uniform float bridge_width;
uniform vec4 bridge_fittings;
uniform vec3 bridge_airflow;
uniform float bridge_phase;

const vec3 bridge_up = vec3(0.0, 1.0, 0.0);

vec3 bridge_anchor(int node, float across, float height) {
    vec3 state = texelFetch(bridge_state, ivec2(node, 0), 0).xyz;
    float bank_cos = cos(state.z);
    float bank_sin = sin(state.z);
    return bridge_origin + bridge_run * (float(node) / float(bridge_bays))
        + bridge_side * (state.x + across * bank_cos - height * bank_sin)
        + bridge_up * (state.y + height * bank_cos + across * bank_sin);
}

vec3 bridge_mount(float progress, float across, float height) {
    float at = clamp(progress, 0.0, 1.0) * float(bridge_bays);
    int node = min(int(at), bridge_bays - 1);
    return mix(bridge_anchor(node, across, height), bridge_anchor(node + 1, across, height), at - float(node));
}

vec3 carrier_pin(int node, float side) {
    return bridge_anchor(node, side * bridge_width * bridge_fittings.x, -bridge_fittings.y);
}

vec3 hand_pin(int node, float side) {
    return bridge_anchor(node, side * (bridge_width * 0.5 + bridge_fittings.z), bridge_fittings.w);
}
