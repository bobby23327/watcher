#[compute]
#version 450
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"

layout(local_size_x = 32) in;
layout(set=0, binding=0, std430) readonly buffer Survey { vec4 rows[]; };
layout(set=0, binding=1, rgba32f) uniform readonly image2D history;
layout(set=0, binding=2, rgba32f) uniform image2D selected;
layout(push_constant, std430) uniform Frame {
    vec4 eye_clock;
    float tide;
    float blend_step;
    int restart;
    int padding;
} frame;

struct Winner { vec4 strike; vec2 outward; float score; };
struct CrestEntry {
    vec4 strike; // Coast XZ, one-based history slot, strike birth.
    vec4 blend;  // Seaward direction, blend progress, previous target.
};
const CrestEntry EMPTY_ENTRY = CrestEntry(vec4(0.0), vec4(0.0));

ivec2 crest_pixel(vec2 cell) { return ivec2(floor(cell + float(SPRAY_FIELD_SIDE) * 0.5)); }

float crest_range(vec2 cell, float launch) {
    return distance(frame.eye_clock.xyz, vec3(cell.x, frame.tide + launch, cell.y));
}

float candidate_score(vec2 cell, ivec2 pixel, int slot, vec4 hit) {
    if (hit.z <= 0.0) return 0.0;
    float range_m = crest_range(cell, hit.y);
    if (range_m >= WATER_BODY_RANGE_M.y) return 0.0;
    // Small slaps can shed beads well before they have enough water to draw a folded sheet.
    float beads = 0.15 * hit.z * (1.0 - smoothstep(FINE_JET_RANGE_M.x, FINE_JET_RANGE_M.y, range_m));
    float wet = max(water_body_energy(hit), beads);
    if (wet <= 0.0) return 0.0;
    SprayStrike strike = SprayStrike(hit, imageLoad(history, spray_record_pixel(pixel, slot, 1)));
    float seed = spray_seed(pixel, hit.x), scale = surge_scale(hit.w);
    int form = surge_form(strike, seed);
    float age = frame.eye_clock.w - hit.x - surge_delay(SURGE_LEAD, form, seed);
    float life = age / spray_duration(SURGE_LEAD, hit.z, scale, seed);
    if (life <= 0.0 || life >= 1.0) return 0.0;
    float impulse = wet * (0.45 + 0.55 * scale) * (form == SURGE_SPILL ? 0.72 : 1.0);
    return impulse * (0.25 + 0.75 * smoothstep(0.0, 0.14, life)) * (1.0 - smoothstep(0.62, 1.0, life)) / (8.0 + range_m);
}

void consider_cell(vec4 cell, inout Winner first, inout Winner second) {
    ivec2 pixel = crest_pixel(cell.xy);
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
        vec4 hit = imageLoad(history, spray_record_pixel(pixel, slot, 0));
        float score = candidate_score(cell.xy, pixel, slot, hit);
        Winner candidate = Winner(vec4(cell.xy, float(slot + 1), hit.x), cell.zw, score);
        if (score > first.score) { second = first; first = candidate; }
        else if (score > second.score) second = candidate;
    }
}

CrestEntry advance_entry(int index, Winner first, Winner second) {
    vec4 strike = imageLoad(selected, ivec2(index, 0));
    if (strike.z < 1.0) return EMPTY_ENTRY;
    vec4 hit = imageLoad(history, spray_record_pixel(crest_pixel(strike.xy), int(strike.z) - 1, 0));
    if (hit.z <= 0.0 || hit.x != strike.w || crest_range(strike.xy, hit.y) >= WATER_BODY_RANGE_M.y) return EMPTY_ENTRY;
    vec4 blend = imageLoad(selected, ivec2(index, 1));
    // A change of rank starts at the last displayed blend, including on a reversal.
    blend.z = clamp(blend.z + (blend.w > 0.0 ? frame.blend_step : -frame.blend_step), 0.0, 1.0);
    bool wanted = all(equal(strike, first.strike)) || all(equal(strike, second.strike));
    blend.w = wanted ? 1.0 : 0.0;
    return blend.z > 0.0 || wanted ? CrestEntry(strike, blend) : EMPTY_ENTRY;
}

void admit(Winner winner, inout CrestEntry entries[CREST_SLOTS_PER_BUCKET]) {
    if (winner.score <= 0.0) return;
    int free_slot = -1;
    for (int i = 0; i < CREST_SLOTS_PER_BUCKET; i++) {
        if (all(equal(entries[i].strike, winner.strike))) return;
        if (free_slot < 0 && entries[i].strike.z < 1.0) free_slot = i;
    }
    // During repeated swaps, a winner keeps its curtain until a fading entry releases a slot.
    if (free_slot >= 0) entries[free_slot] = CrestEntry(winner.strike, vec4(winner.outward, float(frame.restart), 1.0));
}

void main() {
    int index = int(gl_GlobalInvocationID.x);
    if (index >= CREST_BUCKET_SIDE * CREST_BUCKET_SIDE) return;
    ivec2 bucket = ivec2(index % CREST_BUCKET_SIDE, index / CREST_BUCKET_SIDE);
    ivec2 offset = bucket - crest_bucket(frame.eye_clock.xz);
    bool in_view = all(lessThanEqual(abs(offset), ivec2(CREST_VIEW_BUCKETS / 2)));
    Winner first = Winner(vec4(0.0), vec2(0.0), 0.0), second = first;
    if (in_view) {
        ivec2 span = ivec2(rows[index].xy);
        for (int at = span.x; at < span.x + span.y; at++) consider_cell(rows[at], first, second);
    }
    int base = crest_bucket_start(bucket);
    CrestEntry entries[CREST_SLOTS_PER_BUCKET];
    for (int i = 0; i < CREST_SLOTS_PER_BUCKET; i++)
        entries[i] = in_view && frame.restart == 0 ? advance_entry(base + i, first, second) : EMPTY_ENTRY;
    admit(first, entries);
    admit(second, entries);
    for (int i = 0; i < CREST_SLOTS_PER_BUCKET; i++) {
        imageStore(selected, ivec2(base + i, 0), entries[i].strike);
        imageStore(selected, ivec2(base + i, 1), entries[i].blend);
    }
}
