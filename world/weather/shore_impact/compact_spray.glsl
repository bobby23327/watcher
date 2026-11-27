#[compute]
#version 450
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"

layout(local_size_x = 64) in;

struct Cell { vec2 position; vec2 outward; int kind; int padding; };
struct Instance { vec4 row0; vec4 row1; vec4 row2; vec4 data; };
layout(set = 0, binding = 0, rgba32f) uniform readonly image2D spray_history;
layout(set = 0, binding = 1, std430) readonly buffer Cells { Cell cells[]; };
layout(set = 0, binding = 2, std430) writeonly buffer Instances { Instance instances[]; };
layout(set = 0, binding = 3, std430) buffer Command { uint index_count; uint instance_count; };
layout(push_constant, std430) uniform Frame {
    vec4 eye_and_clock;
    uint count;
    uint include_mist;
    uint padding_y;
    uint padding_z;
};

const int PILE = 2;

void emit_sheet(Cell cell, int slot, int lane) {
    uint index = atomicAdd(instance_count, 1u);
    vec2 n = cell.outward;
    instances[index].row0 = vec4(n.y, 0.0, n.x, cell.position.x);
    instances[index].row1 = vec4(0.0, 1.0, 0.0, 0.0);
    instances[index].row2 = vec4(-n.x, 0.0, n.y, cell.position.y);
    instances[index].data = vec4(cell.position, float(slot * SPRAY_LANES + lane), 0.0);
}

void draw_strike(Cell cell, ivec2 pixel, int slot) {
    vec4 contact = imageLoad(spray_history, spray_record_pixel(pixel, slot, 0));
    float age = eye_and_clock.w - contact.x;
    bool pile = cell.kind == PILE;
    if (contact.z <= 0.0 || age < 0.0 || age >= spray_retention(contact, pile)) return;
    if (pile) {
        emit_sheet(cell, slot, SPRAY_RING);
        return;
    }
    float eye_range = distance(eye_and_clock.xyz, vec3(cell.position.x, contact.y, cell.position.y));
    for (int lane = SPRAY_COLUMN; lane < SURGE_LEAD; lane++) {
        if (lane == SPRAY_MIST && include_mist == 0u) continue;
        if (lane == SPRAY_RING || spray_detail_weight(lane, eye_range, contact.z) <= 0.0) continue;
        if (age < spray_duration(lane, contact.z, 0.0, 0.0)) emit_sheet(cell, slot, lane);
    }
    if (surge_coverage(contact) <= 0.0) return;
    SprayStrike strike = SprayStrike(contact, imageLoad(spray_history, spray_record_pixel(pixel, slot, 1)));
    // Match the fixed batch's decoded lifetime so the last visible frame survives compaction.
    float scale = surge_scale(contact.w), seed = spray_seed(pixel, contact.x);
    int form = surge_form(strike, seed);
    for (int lane = SURGE_LEAD; lane < SPRAY_LANES; lane++) {
        if (lane == SURGE_VEIL && include_mist == 0u) continue;
        float elapsed = age - surge_delay(lane, form, scale, seed);
        if (elapsed >= 0.0 && elapsed < spray_duration(lane, contact.z, scale, seed) &&
            surge_layer_weight(lane, form, scale, seed) > 0.0) emit_sheet(cell, slot, lane);
    }
}

void main() {
    uint index = gl_GlobalInvocationID.x;
    if (index >= count) return;
    Cell cell = cells[index];
    ivec2 pixel = ivec2(floor(cell.position + float(SPRAY_FIELD_SIDE) * 0.5));
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) draw_strike(cell, pixel, slot);
}
