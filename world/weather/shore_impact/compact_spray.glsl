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
    float tide;
    uint padding;
};

const int PILE = 2;

void emit_instance(Cell cell, int key, int panel) {
    uint index = atomicAdd(instance_count, 1u);
    vec2 n = cell.outward;
    instances[index].row0 = vec4(n.y, 0.0, n.x, cell.position.x);
    instances[index].row1 = vec4(0.0, 1.0, 0.0, 0.0);
    instances[index].row2 = vec4(-n.x, 0.0, n.y, cell.position.y);
    instances[index].data = vec4(cell.position, float(key), float(panel));
}

void emit_sheet(Cell cell, int slot, int lane) {
    emit_instance(cell, slot * SPRAY_LANES + lane, 0);
}

bool active_lobe(int lane, float scale, float energy, vec3 profile) {
    int form = int(profile.z);
    float elapsed = eye_and_clock.w - profile.x - surge_delay(lane, form, profile.y);
    return elapsed >= 0.0 && elapsed < spray_duration(lane, energy, scale, profile.y) &&
        surge_layer_weight(lane, form, scale, profile.y) > 0.0;
}

void draw_surge(Cell cell, ivec2 pixel, int slot, vec4 contact) {
    if (surge_coverage(contact) <= 0.0) return;
    SprayStrike strike = SprayStrike(contact, imageLoad(spray_history, spray_record_pixel(pixel, slot, 1)));
    float seed = spray_seed(pixel, contact.x);
    vec3 profile = vec3(contact.x, seed, float(surge_form(strike, seed)));
    float scale = surge_scale(contact.w);
    for (int lane = SURGE_LEAD; lane <= SURGE_FLANK; lane++)
        if (active_lobe(lane, scale, contact.z, profile)) emit_sheet(cell, slot, lane);
}

void draw_fringe(Cell cell, ivec2 pixel, int slot, vec4 contact, float eye_range, float age, float base_seed) {
    if (eye_range >= FRINGE_MID_RANGE_M.y || age >= FRINGE_MAX_DELAY_S + fringe_duration(1, contact.z, 1.0)) return;
    // The first wing has the lowest launch threshold and the widest viewing range.
    if (fringe_visibility(1, eye_range, contact) <= 0.0) return;
    float along = imageLoad(spray_history, spray_record_pixel(pixel, slot, 1)).x;
    for (int panel = 1; panel <= FRINGE_SPLASH_COUNT; panel++) {
        if (panel > 1 && fringe_visibility(panel, eye_range, contact) <= 0.0) continue;
        float seed = fringe_seed(panel, base_seed);
        float elapsed = age - fringe_delay(panel, seed, along);
        if (elapsed >= 0.0 && elapsed < fringe_duration(panel, contact.z, seed))
            emit_instance(cell, slot * SPRAY_LANES + SPRAY_COLUMN, panel);
    }
}

void draw_tall_column(Cell cell, int slot, vec4 contact, float age, float base_seed) {
    if (contact.w <= TALL_SPRAY_DRIVE_M.x || contact.z <= TALL_SPRAY_ENERGY.x || age < TALL_SPRAY_DELAY_S.x) return;
    float seed = tall_spray_seed(base_seed);
    if (tall_spray_weight(contact, seed) <= 0.0) return;
    float elapsed = age - tall_spray_delay(seed);
    if (elapsed >= 0.0 && elapsed < tall_spray_duration(contact, seed))
        emit_instance(cell, slot * SPRAY_LANES + SPRAY_COLUMN, TALL_SPRAY_PANEL);
}

void draw_cliff_spume(Cell cell, int slot, vec4 contact, float age, float base_seed) {
    if (age < CLIFF_SPUME_DELAY_S.x || age >= CLIFF_SPUME_END_S.y || cliff_spume_weight(contact, base_seed) <= 0.0) return;
    float elapsed = age - cliff_spume_delay(base_seed);
    if (elapsed >= 0.0 && elapsed < cliff_spume_duration(contact, base_seed))
        emit_instance(cell, slot * SPRAY_LANES + SPRAY_COLUMN, CLIFF_SPUME_PANEL);
}

void draw_strike(Cell cell, ivec2 pixel, int slot) {
    vec4 contact = imageLoad(spray_history, spray_record_pixel(pixel, slot, 0));
    float age = eye_and_clock.w - contact.x;
    bool pile = cell.kind == PILE;
    if (contact.z <= 0.0 || age < 0.0) return;
    if (!pile && include_mist != 0u) {
        float landing = imageLoad(spray_history, spray_landing_pixel(pixel, slot)).w;
        float elapsed = eye_and_clock.w - landing;
        if (landing > 0.0 && elapsed >= 0.0 && elapsed < landing_mist_duration(surge_scale(contact.w)))
            emit_sheet(cell, slot, SURGE_VEIL);
    }
    if (age >= spray_retention(contact, pile)) return;
    if (pile) {
        emit_sheet(cell, slot, SPRAY_RING);
        return;
    }
    float eye_range = distance(eye_and_clock.xyz, vec3(cell.position.x, contact.y + tide, cell.position.y));
    float seed = spray_seed(pixel, contact.x);
    draw_cliff_spume(cell, slot, contact, age, seed);
    for (int lane = SPRAY_COLUMN; lane < SURGE_LEAD; lane++) {
        if (lane == SPRAY_MIST && include_mist == 0u) continue;
        if (lane == SPRAY_RING || spray_detail_weight(lane, eye_range, contact.z) <= 0.0) continue;
        float elapsed = age - surge_delay(lane, 0, 0.0);
        if (elapsed >= 0.0 && elapsed < spray_duration(lane, contact.z, 0.0, seed)) emit_sheet(cell, slot, lane);
    }
    draw_tall_column(cell, slot, contact, age, seed);
    draw_fringe(cell, pixel, slot, contact, eye_range, age, seed);
    draw_surge(cell, pixel, slot, contact);
}

void main() {
    uint index = gl_GlobalInvocationID.x;
    if (index >= count) return;
    Cell cell = cells[index];
    ivec2 pixel = ivec2(floor(cell.position + float(SPRAY_FIELD_SIDE) * 0.5));
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) draw_strike(cell, pixel, slot);
}
