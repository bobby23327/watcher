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
int recent_crest_slot(ivec2 pixel) {
    vec4 hit = imageLoad(impacts, pixel);
    if (hit.z > CREST_ENERGY.x && frame.clock - hit.x <= CREST_COHERENCE_S) {
        for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
            vec4 contact = imageLoad(history, spray_record_pixel(pixel, slot, 0));
            if (contact.x != hit.x || crest_energy(contact) <= 0.0) continue;
            vec4 shore = imageLoad(history, spray_record_pixel(pixel, slot, 1));
            float seed = spray_seed(pixel, hit.x);
            int form = surge_form(SprayStrike(contact, shore), seed);
            if (form != SURGE_SPILL) return slot;
        }
    }
    return -1;
}

ivec2 texel(Cell cell) { return ivec2(floor(cell.position + float(SPRAY_FIELD_SIDE) * 0.5)); }

void main() {
    int index = int(gl_GlobalInvocationID.x);
    if (index >= frame.count) return;
    Cell cell = cells[index];
    if (cell.neighbors.x < 0) return;
    ivec2 pixel = texel(cell);
    if (imageLoad(impacts, pixel).x != frame.clock) return;
    int slot = recent_crest_slot(pixel);
    if (slot < 0) return;
    vec2 outward = cell.outward;
    int members = 1;
    for (int side = 0; side < 2; side++) {
        int other = cell.neighbors[side];
        if (other < 0) continue;
        if (recent_crest_slot(texel(cells[other])) < 0) continue;
        outward += cells[other].outward;
        members++;
    }
    // Nearby impacts share a cliff tangent. Timing and shape belong to the wave reaching each contact.
    if (members > 1) imageStore(history, spray_alignment_pixel(pixel, slot), vec4(normalize(outward), 0.0, 0.0));
}
