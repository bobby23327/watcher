#[compute]
#version 450
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"

layout(local_size_x = 64) in;
struct Cell { vec2 position; vec2 outward; int kind; int wet_site; ivec2 neighbors; };
layout(set = 0, binding = 0, std430) readonly buffer Coast { Cell cells[]; };
layout(set = 0, binding = 1, rgba32f) uniform readonly image2D impacts;
layout(set = 0, binding = 2, rgba32f) uniform image2D history;
layout(set = 0, binding = 3, rgba32f) uniform image2D wet_history;
layout(push_constant, std430) uniform Observation { float clock; int count; float tide; int survey_mode; } frame;

const int WET_SLOTS = 64;
const float WET_HEIGHT_BOUND_M = 6.25;
ivec2 wet_record(int site, int slot) {
    int linear = site * WET_SLOTS + slot;
    int row = SPRAY_FIELD_SIDE + linear / SPRAY_FIELD_SIDE;
    int page_rows = imageSize(wet_history).y;
    return ivec2(linear % SPRAY_FIELD_SIDE + (row / page_rows) * SPRAY_FIELD_SIDE, row % page_rows);
}

bool spray_started(ivec2 pixel, vec4 hit) {
    if (hit.w == 0.0) return true; // Beach runup has no airborne spray slots.
    for (int i = 0; i < SPRAY_HISTORY_SLOTS; i++) {
        vec4 contact = imageLoad(history, spray_record_pixel(pixel, i, 0));
        if (contact.z > 0.0 && contact.x == hit.x) return true;
    }
    return false;
}

void record_wetting(Cell cell, ivec2 pixel) {
    int site = cell.wet_site < 0 ? ~cell.wet_site : cell.wet_site;
    if (frame.survey_mode != 0 && cell.wet_site < 0) {
        imageStore(wet_history, pixel, vec4(0.0));
        for (int slot = 0; slot < WET_SLOTS; slot++)
            imageStore(wet_history, wet_record(site, slot), vec4(0.0));
    }
    if (cell.kind < 0 || frame.survey_mode < 0) return;
    vec4 hit = imageLoad(impacts, pixel);
    if (hit.z <= 0.0 || hit.x != frame.clock || !spray_started(pixel, hit)) return;
    vec4 head = imageLoad(wet_history, pixel);
    int latest = int(head.y);
    if (head.z > 0.0 && imageLoad(wet_history, wet_record(site, latest)).x == hit.x) return;
    int slot = head.z > 0.0 ? (latest + 1) % WET_SLOTS : 0;
    hit.y += frame.tide;
    float top = hit.y + WET_HEIGHT_BOUND_M;
    imageStore(wet_history, wet_record(site, slot), hit);
    imageStore(wet_history, pixel, vec4(float(site), float(slot), min(float(WET_SLOTS), head.z + 1.0),
        head.z > 0.0 ? max(head.w, top) : top));
}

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

const vec2 FULL_LAYER_PHASE = vec2(0.20, 0.58);
const vec2 CROWN_SHARE_REACH_M = vec2(3.8, 9.0);

vec2 airborne_cover(vec4 contact, ivec2 pixel) {
    float seed = spray_seed(pixel, contact.x);
    float tall_seed = tall_spray_seed(seed);
    vec2 delay = vec2(cliff_spume_delay(seed), tall_spray_delay(tall_seed));
    vec2 duration = vec2(cliff_spume_duration(contact, seed), tall_spray_duration(contact, tall_seed));
    vec2 life = (frame.clock - contact.x - delay) / duration;
    vec2 envelope = smoothstep(vec2(0.0), vec2(FULL_LAYER_PHASE.x), life)
        * (1.0 - smoothstep(vec2(FULL_LAYER_PHASE.y), vec2(1.0), life));
    return envelope * vec2(cliff_spume_weight(contact, seed), tall_spray_weight(contact));
}

vec2 nearby_cover(ivec2 pixel, int omit, vec4 source, float gap_squared) {
    vec2 cover = vec2(0.0);
    for (int i = 0; i < SPRAY_HISTORY_SLOTS; i++) {
        if (i == omit) continue;
        vec4 other = imageLoad(history, spray_record_pixel(pixel, i, 0));
        if (other.z <= 0.0 || other.w <= TALL_SPRAY_HEIGHT_M.x || frame.clock - other.x >= CLIFF_SPUME_END_S.y) continue;
        // A new strike may start well below an older high-water mark on the very same cliff.
        float reach_m = mix(CROWN_SHARE_REACH_M.x, CROWN_SHARE_REACH_M.y, smoothstep(1.35, 4.75, min(source.w, other.w)));
        float dy = (source.y - other.y) * 0.8;
        float overlap = 1.0 - smoothstep(0.0, reach_m * reach_m, gap_squared + dy * dy);
        if (overlap > 0.0) cover += overlap * airborne_cover(other, pixel);
    }
    return cover;
}

void update_crown_overlap(Cell cell, ivec2 pixel) {
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
        vec4 hit = imageLoad(history, spray_record_pixel(pixel, slot, 0));
        float age = frame.clock - hit.x;
        if (hit.z <= 0.0 || hit.w <= 1.35 || age <= 0.0 || age >= CLIFF_SPUME_END_S.y) continue;
        vec2 cover = nearby_cover(pixel, slot, hit, 0.0);
        for (int side = 0; side < 2; side++) {
            int index = cell.neighbors[side];
            if (index < 0) continue;
            Cell neighbor = cells[index];
            vec2 gap = cell.position - neighbor.position;
            cover += nearby_cover(texel(neighbor), -1, hit, dot(gap, gap));
        }
        // The broad mist and tall liquid tongues share some projected water, but the two optical depths differ.
        vec2 excess = vec2(dot(cover, vec2(1.0, 0.40)), dot(cover, vec2(0.45, 0.72)))
            * smoothstep(1.35, 2.65, hit.w);
        ivec2 at = spray_alignment_pixel(pixel, slot);
        vec4 old = imageLoad(history, at);
        if (any(notEqual(excess, old.zw))) imageStore(history, at, vec4(old.xy, excess));
    }
}

void align_new_crest(Cell cell, ivec2 pixel) {
    if (cell.neighbors.x < 0) return;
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

void main() {
    int index = int(gl_GlobalInvocationID.x);
    if (index >= frame.count) return;
    Cell cell = cells[index];
    ivec2 pixel = texel(cell);
    record_wetting(cell, pixel);
    if (frame.survey_mode < 0 || (cell.kind != 1 && cell.kind != 3)) return;
    align_new_crest(cell, pixel);
    update_crown_overlap(cell, pixel);
}
