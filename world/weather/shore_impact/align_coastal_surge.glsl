#[compute]
#version 450
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"

layout(local_size_x = 64) in;
struct Cell { vec2 position; vec2 outward; int kind; int changed; ivec2 neighbors; };
layout(set = 0, binding = 0, std430) readonly buffer Coast { Cell cells[]; };
layout(set = 0, binding = 1, rgba32f) uniform readonly image2D impacts;
layout(set = 0, binding = 2, rgba32f) uniform image2D history;
layout(push_constant, std430) uniform Observation { float clock; int count; } frame;

const float CREST_COHERENCE_S = 0.24;
struct Crest { float birth; int key; float profile; int slot; };

Crest recent_crest(ivec2 pixel) {
    vec4 hit = imageLoad(impacts, pixel);
    if (hit.z > CREST_ENERGY.x && frame.clock - hit.x <= CREST_COHERENCE_S) {
        for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
            vec4 contact = imageLoad(history, spray_record_pixel(pixel, slot, 0));
            if (contact.x != hit.x || crest_energy(contact) <= 0.0) continue;
            vec4 shore = imageLoad(history, spray_record_pixel(pixel, slot, 1));
            float seed = spray_seed(pixel, hit.x);
            int form = surge_form(SprayStrike(contact, shore), seed);
            if (form != SURGE_SPILL) return Crest(hit.x, pixel.y * SPRAY_FIELD_SIDE + pixel.x, float(form) + seed, slot);
        }
    }
    return Crest(0.0, 0, 0.0, -1);
}

ivec2 texel(Cell cell) { return ivec2(floor(cell.position + float(SPRAY_FIELD_SIDE) * 0.5)); }

void main() {
    int index = int(gl_GlobalInvocationID.x);
    if (index >= frame.count) return;
    Cell cell = cells[index];
    if (cell.neighbors.x < 0) return;
    ivec2 pixel = texel(cell);
    if (imageLoad(impacts, pixel).x != frame.clock) return;
    Crest own = recent_crest(pixel);
    if (own.slot < 0) return;
    Crest leader = own;
    vec2 outward = cell.outward;
    int members = 1;
    for (int side = 0; side < 2; side++) {
        int other = cell.neighbors[side];
        if (other < 0) continue;
        Crest crest = recent_crest(texel(cells[other]));
        if (crest.slot < 0) continue;
        outward += cells[other].outward;
        members++;
        if (crest.birth < leader.birth || (crest.birth == leader.birth && crest.key < leader.key)) leader = crest;
    }
    if (members > 1) imageStore(history, spray_alignment_pixel(pixel, own.slot), vec4(normalize(outward), leader.birth, leader.profile));
}
