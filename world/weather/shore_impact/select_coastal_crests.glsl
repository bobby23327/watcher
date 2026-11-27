#[compute]
#version 450
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"

layout(local_size_x = 32) in;
layout(set=0, binding=0, std430) readonly buffer Survey { vec4 rows[]; };
layout(set=0, binding=1, rgba32f) uniform readonly image2D history;
layout(set=0, binding=2, rgba32f) uniform writeonly image2D selected;
layout(push_constant, std430) uniform Frame { vec4 eye_clock; vec4 sea; } frame;

const int COAST_BUCKETS = SPRAY_FIELD_SIDE / CREST_BUCKET_M;
struct Winner { vec4 cell; int slot; float score; };

float candidate_score(vec4 cell, ivec2 pixel, int slot) {
    vec4 hit = imageLoad(history, spray_record_pixel(pixel, slot, 0));
    float wet = water_body_energy(hit);
    if (wet <= 0.0) return 0.0;
    float range_m = distance(frame.eye_clock.xyz, vec3(cell.x, frame.sea.x + hit.y, cell.y));
    if (range_m >= WATER_BODY_RANGE_M.y) return 0.0;
    SprayStrike strike = SprayStrike(hit, imageLoad(history, spray_record_pixel(pixel, slot, 1)));
    float seed = spray_seed(pixel, hit.x), birth = hit.x, scale = surge_scale(hit.w);
    int form = surge_form(strike, seed);
    vec4 aligned = imageLoad(history, spray_alignment_pixel(pixel, slot));
    if (dot(aligned.xy, aligned.xy) > 0.5) { seed = fract(aligned.w); birth = aligned.z; form = int(aligned.w); }
    float age = frame.eye_clock.w - birth - surge_delay(SURGE_LEAD, form, scale, seed);
    float life = age / spray_duration(SURGE_LEAD, hit.z, scale, seed);
    if (life <= 0.0 || life >= 1.0) return 0.0;
    float impulse = wet * (0.45 + 0.55 * scale) * (form == SURGE_SPILL ? 0.72 : 1.0);
    return impulse * (0.25 + 0.75 * smoothstep(0.0, 0.14, life)) * (1.0 - smoothstep(0.62, 1.0, life)) / (8.0 + range_m);
}

void consider_cell(vec4 cell, inout Winner first, inout Winner second) {
    ivec2 pixel = ivec2(floor(cell.xy + float(SPRAY_FIELD_SIDE) * 0.5));
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
        float score = candidate_score(cell, pixel, slot);
        if (score > first.score) { second = first; first = Winner(cell, slot, score); }
        else if (score > second.score) second = Winner(cell, slot, score);
    }
}

void publish(int index, Winner winner) {
    imageStore(selected, ivec2(index, 0), vec4(winner.cell.xy, float(winner.slot + 1), 0.0));
    imageStore(selected, ivec2(index, 1), vec4(winner.cell.zw, 0.0, 0.0));
}

void main() {
    int index = int(gl_LocalInvocationID.x);
    if (index >= CREST_VIEW_BUCKETS * CREST_VIEW_BUCKETS) return;
    ivec2 eye_bucket = ivec2(floor((frame.eye_clock.xz + float(SPRAY_FIELD_SIDE) * 0.5) / float(CREST_BUCKET_M)));
    ivec2 bucket = eye_bucket + ivec2(index % CREST_VIEW_BUCKETS, index / CREST_VIEW_BUCKETS) - CREST_VIEW_BUCKETS / 2;
    Winner first = Winner(vec4(0.0), -1, 0.0), second = first;
    if (all(greaterThanEqual(bucket, ivec2(0))) && all(lessThan(bucket, ivec2(COAST_BUCKETS)))) {
        ivec2 span = ivec2(rows[bucket.y * COAST_BUCKETS + bucket.x].xy);
        for (int at = span.x; at < span.x + span.y; at++) consider_cell(rows[at], first, second);
    }
    publish(2 * index, first);
    publish(2 * index + 1, second);
}
