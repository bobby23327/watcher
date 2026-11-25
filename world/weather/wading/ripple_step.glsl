#[compute]
#version 450

layout(local_size_x = 8, local_size_y = 8) in;
layout(r16f, set = 0, binding = 0) uniform readonly image2D older_height;
layout(r16f, set = 0, binding = 1) uniform readonly image2D last_height;
layout(r16f, set = 0, binding = 2) uniform writeonly image2D next_height;

layout(push_constant, std430) uniform Step {
    ivec2 origin;
    ivec2 last_origin;
    ivec2 older_origin;
    int history_steps;
    float cell_m;
    vec2 player_xz;
    vec2 drive_velocity;
} step;

// At 16 m / 256 cells and 60 Hz this corresponds to 1.65 m/s.
const float COURANT_SQUARED = 0.1936;
const float VELOCITY_RETENTION = 0.978;
const float SPONGE_WIDTH_M = 1.5;
const float LEG_REACH_M = 0.29;
const float DRIVE_PER_MPS = 0.0018;

bool in_window(ivec2 cell, ivec2 origin, ivec2 size) {
    ivec2 offset = cell - origin;
    return all(greaterThanEqual(offset, ivec2(0))) && all(lessThan(offset, size));
}

float last_at(ivec2 cell, ivec2 size) {
    if (step.history_steps == 0 || !in_window(cell, step.last_origin, size)
            || !in_window(cell, step.origin, size)) return 0.0;
    return imageLoad(last_height, cell & (size - 1)).r;
}

float player_drive(ivec2 cell) {
    vec2 radial = ((vec2(cell) + 0.5) * step.cell_m - step.player_xz) / LEG_REACH_M;
    float fraction = dot(radial, radial);
    if (fraction >= 1.0) return 0.0;
    float falloff = 1.0 - fraction;
    return DRIVE_PER_MPS * falloff * falloff * dot(radial, step.drive_velocity);
}

void main() {
    ivec2 local = ivec2(gl_GlobalInvocationID.xy);
    ivec2 size = imageSize(next_height);
    ivec2 cell = step.origin + local;
    ivec2 texel = cell & (size - 1);
    float current = last_at(cell, size);
    float older = 0.0;
    if (step.history_steps >= 2 && in_window(cell, step.last_origin, size)
            && in_window(cell, step.older_origin, size)) older = imageLoad(older_height, texel).r;
    float curvature = last_at(cell + ivec2(1, 0), size) + last_at(cell - ivec2(1, 0), size)
            + last_at(cell + ivec2(0, 1), size) + last_at(cell - ivec2(0, 1), size) - 4.0 * current;
    ivec2 edge = min(local, size - 1 - local);
    float sponge = smoothstep(0.0, SPONGE_WIDTH_M, float(min(edge.x, edge.y)) * step.cell_m);
    float velocity = mix(0.65, VELOCITY_RETENTION, sponge) * (current - older);
    float height = current + velocity + COURANT_SQUARED * curvature + player_drive(cell);
    imageStore(next_height, texel, vec4(height * mix(0.94, 1.0, sponge)));
}
