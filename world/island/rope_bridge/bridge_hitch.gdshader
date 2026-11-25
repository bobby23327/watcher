shader_type spatial;
#include "res://world/island/rope_bridge/bridge_frame.gdshaderinc"

void vertex() {
    int bay = int(INSTANCE_CUSTOM.x);
    float side = INSTANCE_CUSTOM.y;
    vec3 a = hand_pin(bay, side);
    vec3 b = hand_pin(bay + 1, side);
    vec3 along = normalize(b - a);
    vec3 right = normalize(cross(bridge_up, along));
    mat3 frame = mat3(right, cross(along, right), along);
    VERTEX = a + frame * VERTEX;
    NORMAL = frame * NORMAL;
}

void fragment() {
    ALBEDO = COLOR.rgb;
    ROUGHNESS = 0.79;
}
