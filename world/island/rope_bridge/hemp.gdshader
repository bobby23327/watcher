shader_type spatial;
#include "res://world/island/rope_bridge/bridge_frame.gdshaderinc"

uniform bool rope_detail = true;
uniform sampler2D shore_cords : filter_nearest, repeat_disable;
uniform vec4 hemp : source_color = vec4(0.34, 0.28, 0.19, 1.0);
uniform vec4 salt : source_color = vec4(0.67, 0.61, 0.49, 1.0);
varying float segment_metres;

const int CARRIER = 0;
const int HAND = 1;
const int LOWER = 2;
const int HANGER = 3;
const int DIAGONAL = 4;
const int FREE_END = 5;
const int FRAY = 6;
const int SHORE = 7;
const float CARRIER_SWEEP = 0.024;
const float CARRIER_SLACK = 0.008;
const float HANGER_SWEEP = 0.092;
const float SHORE_SWEEP = 0.065;

vec3 free_span_wind(vec3 chord, float travel, float phase) {
    vec3 axis = normalize(chord);
    vec3 crossflow = bridge_airflow - axis * dot(bridge_airflow, axis);
    float speed = length(crossflow);
    float normalized_flow = min(speed / 18.0, 1.3);
    float pressure = normalized_flow * normalized_flow;
    float gust = 0.73 + 0.27 * sin(bridge_phase * 0.56 + phase);
    return crossflow * (travel * pressure * gust / max(speed, 0.01));
}

void shore_span(int index, out vec3 a, out vec3 b, out vec3 bow, out float radius) {
    a = texelFetch(shore_cords, ivec2(index, 0), 0).xyz;
    b = texelFetch(shore_cords, ivec2(index, 1), 0).xyz;
    vec4 rest = texelFetch(shore_cords, ivec2(index, 2), 0);
    bow = rest.xyz + free_span_wind(b - a, SHORE_SWEEP, float(index) * 1.1);
    radius = rest.w;
}

void rope_span(vec4 binding, out vec3 a, out vec3 b, out vec3 bow, out float radius) {
    int bay = int(binding.x);
    int side = int(binding.y);
    int kind = int(binding.z);
    if (kind == SHORE) {
        shore_span(bay, a, b, bow, radius);
        return;
    }
    if (kind >= FREE_END) {
        int break_index = int(binding.x);
        int end = int(binding.y);
        int row = 3 + 2 * break_index + end;
        int index = int(binding.w);
        if (kind == FREE_END) {
            a = texelFetch(bridge_state, ivec2(index, row), 0).xyz;
            b = texelFetch(bridge_state, ivec2(index + 1, row), 0).xyz;
            radius = mix(0.035, 0.024, float(index) / 6.0);
        } else {
            a = texelFetch(bridge_state, ivec2(7, row), 0).xyz;
            vec3 prev = texelFetch(bridge_state, ivec2(6, row), 0).xyz;
            b = a + (a - prev) * (0.8 + 0.18 * float(index)) + bridge_side * (float(index) - 2.0) * 0.017;
            radius = 0.0055;
        }
        bow = vec3(0.0);
        return;
    }

    float sign_side = float(side * 2 - 1);
    vec4 curve = texelFetch(bridge_state, ivec2(bay, 1 + side), 0);
    if (kind == CARRIER || kind == HANGER) {
        a = carrier_pin(bay, sign_side);
        b = kind == CARRIER ? carrier_pin(bay + 1, sign_side) : hand_pin(bay, sign_side);
        radius = kind == CARRIER ? 0.043 : 0.019;
        float lag = kind == CARRIER ? 0.85 : 2.9;
        float travel = kind == CARRIER ? CARRIER_SWEEP : HANGER_SWEEP;
        bow = free_span_wind(b - a, travel, lag + 0.66 * float(bay) + 0.4 * float(side));
        vec3 axis = normalize(b - a);
        bow += (curve.xyz - axis * dot(curve.xyz, axis)) * (kind == CARRIER ? 0.20 : 0.56);
        if (kind == CARRIER) bow -= bridge_up * CARRIER_SLACK;
        return;
    }
    vec3 ha = hand_pin(bay, sign_side);
    vec3 hb = hand_pin(bay + 1, sign_side);
    bow = curve.xyz;
    if (kind == HAND) {
        a = ha; b = hb; radius = 0.038;
        bow.y -= curve.w;
    } else {
        a = mix(carrier_pin(bay, sign_side), ha, kind == LOWER ? 0.46 : 0.045);
        b = mix(carrier_pin(bay + 1, sign_side), hb, kind == LOWER ? 0.46 : 0.81);
        radius = kind == LOWER ? 0.014 : 0.012;
    }
}

void vertex() {
    vec3 a, b, bow;
    float radius;
    rope_span(INSTANCE_CUSTOM, a, b, bow, radius);
    float t = VERTEX.y + 0.5;
    float load_shape = 4.0 * t * (1.0 - t);
    vec3 travel = b - a;
    vec3 axis = normalize(travel + bow * (4.0 - 8.0 * t));
    vec3 ref_up = abs(axis.y) < 0.91 ? bridge_up : vec3(1.0, 0.0, 0.0);
    vec3 right = normalize(cross(axis, ref_up));
    vec3 radial = right * VERTEX.x + cross(right, axis) * VERTEX.z;
    vec3 center = mix(a, b, t) + load_shape * bow;
    if (rope_detail && int(INSTANCE_CUSTOM.z) == HAND) {
        float gust = smoothstep(5.0, 19.0, length(bridge_airflow));
        center += right * (0.007 * gust * load_shape
            * sin(4.0 * bridge_phase - 14.0 * t + INSTANCE_CUSTOM.x * 2.7));
    }
    segment_metres = length(travel);
    float braid = TAU * (UV.x * 3.0 + UV.y * segment_metres * 3.0);
    VERTEX = center + radial * radius * (rope_detail ? 0.94 + 0.06 * cos(braid) : 1.0);
    NORMAL = normalize(radial);
    TANGENT = normalize(cross(axis, NORMAL));
    BINORMAL = axis;
}

void fragment() {
    float spiral = TAU * (UV.x * 3.0 + UV.y * segment_metres * 3.0);
    float lay = rope_detail ? sin(spiral) : 0.0;
    float thread = rope_detail ? sin(spiral * 6.0 + UV.x * TAU) * 0.5 + 0.5 : 0.0;
    ALBEDO = mix(hemp.rgb, salt.rgb, 0.34 + 0.24 * lay + 0.11 * thread);
    ROUGHNESS = 0.87;
}
