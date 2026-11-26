#[compute]
#version 450
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"

layout(local_size_x = 64) in;
layout(set = 0, binding = 0, rgba32f) uniform readonly image2D events;
layout(set = 0, binding = 1, std430) readonly buffer Cells { vec4 cells[]; };
struct Instance { vec4 row0; vec4 row1; vec4 row2; vec4 data; };
layout(set = 0, binding = 2, std430) writeonly buffer Instances { Instance instances[]; };
layout(set = 0, binding = 3, std430) buffer Command { uint index_count; uint instance_count; };
layout(push_constant, std430) uniform Frame { vec4 eye_and_clock; uint count; float activity; float swell_rms_m; uint padding; };

const int ROCK = 1;
const int PILE = 2;
const int COLUMN = 0;
const int RING = 1;
const int MIST = 2;
const int FIRST_DROPLET = 3;
const int DROPLETS_PER_BURST = 3;
const float MIST_DISTANCE_M = 55.0;
const float DROPLET_DISTANCE_M = 25.0;
const float MIST_ENERGY = 0.40;
const float DROPLET_ENERGY = 0.22;
const float DOMAIN_HALF_M = 128.0;
const vec2 MIST_LIFETIME_S = vec2(1.85, 3.20);

void emit_sheet(vec4 cell, vec4 event, int lane, float seed) {
    uint slot = atomicAdd(instance_count, 1u);
    instances[slot].row0 = vec4(cell.w, 0.0, cell.z, cell.x);
    instances[slot].row1 = vec4(0.0, 1.0, 0.0, event.y);
    instances[slot].row2 = vec4(-cell.z, 0.0, cell.w, cell.y);
    instances[slot].data = vec4(event.x, event.z, float(lane), seed);
}

void emit_surge_sheets(vec4 cell, vec4 event, float age, float seed) {
    float surge = surge_weight(event.z, swell_rms_m);
    if (surge <= 0.0) return;
    for (int lane = SURGE_LEFT; lane <= SURGE_APRON; lane++) {
        float elapsed = age - surge_delay(lane);
        if (elapsed >= 0.0 && elapsed < surge_duration(lane, surge)) emit_sheet(cell, event, lane, seed);
    }
}

void main() {
    uint index = gl_GlobalInvocationID.x;
    if (index >= count) return;
    vec4 cell = cells[index];
    ivec2 address = ivec2(floor(cell.xy + DOMAIN_HALF_M));
    vec4 event = imageLoad(events, address);
    int kind = int(event.w + 0.5);
    float age = eye_and_clock.w - event.x;
    if (event.z <= 0.0 || (kind != ROCK && kind != PILE) || age < 0.0 || age >= SURGE_MAX_LIFETIME_S) return;
    float seed = fract(sin(dot(cell.xy, vec2(12.9898, 78.233))) * 43758.5453);
    float length_s = kind == ROCK ? mix(1.15, 2.6, event.z) : mix(0.65, 1.15, event.z);
    if (age < length_s) emit_sheet(cell, event, kind == ROCK ? COLUMN : RING, seed);
    if (kind != ROCK) return;
    emit_surge_sheets(cell, event, age, seed);
    float distance_m = distance(eye_and_clock.xyz, vec3(cell.x, event.y, cell.y));
    if (distance_m < MIST_DISTANCE_M && event.z > MIST_ENERGY && age < mix(MIST_LIFETIME_S.x, MIST_LIFETIME_S.y, event.z))
        emit_sheet(cell, event, MIST, seed);
    if (distance_m < DROPLET_DISTANCE_M && event.z > DROPLET_ENERGY && age < mix(0.70, 1.45, event.z)) {
        for (int i = 0; i < DROPLETS_PER_BURST; i++) emit_sheet(cell, event, FIRST_DROPLET + i, seed);
    }
}
