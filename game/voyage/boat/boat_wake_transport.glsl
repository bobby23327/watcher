#[compute]
#version 450

layout(local_size_x = 8, local_size_y = 8) in;
layout(rgba16f, set = 0, binding = 0) uniform readonly image2D previous_field;
layout(rgba16f, set = 0, binding = 1) uniform writeonly image2D wake_field;

layout(push_constant, std430) uniform Step {
    ivec2 window;
    ivec2 previous_window;
    vec4 shaft_sweep;
    vec4 jet_power;
    vec4 drift;
    float cell_m;
    int has_history;
} step;

const vec4 DECAY_PER_SECOND = vec4(0.42, 0.15, 0.72, 0.72);
const vec2 JET_LENGTH_M = vec2(0.55, 2.35);
const vec2 SURFACE_RADIUS_M = vec2(0.40, 0.92);
const float AERATION_WIDTH_RATIO = 1.45;
const float EDGE_DISSIPATION_M = 2.0;
const float VISIBLE_STATE = 0.0008;
const float SPREAD_MPS = 0.78;

bool within(ivec2 cell, ivec2 base, ivec2 size) {
    ivec2 offset = cell - base;
    return all(greaterThanEqual(offset, ivec2(0))) && all(lessThan(offset, size));
}

vec4 history_at(ivec2 cell, ivec2 size) {
    if (!within(cell, step.previous_window, size) || !within(cell, step.window, size)) return vec4(0.0);
    return imageLoad(previous_field, cell & (size - 1));
}

vec4 backtrace(vec2 cell, vec2 drift, ivec2 size) {
    vec2 source = cell - drift * (step.jet_power.w / step.cell_m);
    ivec2 base = ivec2(floor(source));
    vec2 fraction = fract(source);
    vec4 a = mix(history_at(base, size), history_at(base + ivec2(1, 0), size), fraction.x);
    vec4 b = mix(history_at(base + ivec2(0, 1), size), history_at(base + ivec2(1), size), fraction.x);
    return mix(a, b, fraction.y);
}

vec4 transported(ivec2 cell, ivec2 size, vec4 decay) {
    if (step.has_history == 0) return vec4(0.0);
    vec4 nearest = history_at(cell, size);
    vec4 foam = backtrace(vec2(cell), step.drift.xy + nearest.ba, size);
    // Gas remains visible below the foam as the surface film blows downwind.
    float bubbles = backtrace(vec2(cell), step.drift.zw + 0.42 * nearest.ba, size).g;
    return vec4(foam.r, bubbles, foam.ba) * decay;
}

vec2 nearest_on_sweep(vec2 point, vec2 start, vec2 end) {
    vec2 sweep = end - start;
    return start + sweep * clamp(dot(point - start, sweep) / max(dot(sweep, sweep), 0.0001), 0.0, 1.0);
}

vec4 shaft_source(vec2 point) {
    float power = step.jet_power.z;
    if (power <= 0.0) return vec4(0.0);
    vec2 shaft = step.shaft_sweep.xy;
    vec2 jet = step.jet_power.xy;
    vec2 previous = step.shaft_sweep.zw;
    vec2 end = shaft + mix(JET_LENGTH_M.x, JET_LENGTH_M.y, power) * jet;
    float radius = mix(SURFACE_RADIUS_M.x, SURFACE_RADIUS_M.y, power);
    vec2 margin = vec2(radius * AERATION_WIDTH_RATIO);
    if (any(lessThan(point, min(previous, min(shaft, end)) - margin)) ||
            any(greaterThan(point, max(previous, max(shaft, end)) + margin))) return vec4(0.0);
    vec2 nearest = nearest_on_sweep(point, previous, shaft);
    vec2 jet_point = nearest_on_sweep(point, shaft, end);
    float jet_distance = length(point - jet_point);
    float distance_m = min(length(point - nearest), jet_distance);
    float foam = 1.0 - smoothstep(radius * 0.25, radius, distance_m);
    float gas = 1.0 - smoothstep(radius * 0.36, radius * AERATION_WIDTH_RATIO, distance_m);
    vec2 across = vec2(-jet.y, jet.x);
    float spread = smoothstep(-radius, radius, dot(point - nearest, across)) * 2.0 - 1.0;
    return vec4(foam, gas * 0.7, across * spread * foam * SPREAD_MPS) * power;
}

void main() {
    ivec2 size = imageSize(wake_field);
    ivec2 local = ivec2(gl_GlobalInvocationID.xy);
    ivec2 cell = step.window + local;
    vec2 point = (vec2(cell) + 0.5) * step.cell_m;
    vec4 previous = transported(cell, size, exp(-step.jet_power.w * DECAY_PER_SECOND));
    vec4 source = shaft_source(point);
    vec4 field = vec4(max(previous.rg, source.rg), mix(previous.ba, source.ba, source.r));
    ivec2 edge = min(local, size - 1 - local);
    field *= smoothstep(0.0, EDGE_DISSIPATION_M, float(min(edge.x, edge.y)) * step.cell_m);
    if (max(field.r, field.g) < VISIBLE_STATE) field = vec4(0.0);
    imageStore(wake_field, cell & (size - 1), field);
}
