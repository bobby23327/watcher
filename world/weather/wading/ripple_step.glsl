#[compute]
#version 450

layout(local_size_x = 8, local_size_y = 8) in;
layout(rgba16f, set = 0, binding = 0) uniform readonly image2D previous_state;
layout(rgba16f, set = 0, binding = 1) uniform writeonly image2D next_state;
layout(set = 0, binding = 2) uniform sampler2D background;

layout(push_constant, std430) uniform Step {
    ivec2 origin;
    ivec2 last_origin;
    vec2 player_xz;
    vec2 drive_velocity;
    float dt;
    float cell_m;
    float gravity;
    int has_history;
    vec4 pressure;
} step;

const float SPONGE_WIDTH_M = 1.5;
const float INTERIOR_DECAY_PER_S = 0.65;
const float EDGE_DECAY_PER_S = 20.0;
const float LEG_REACH_M = 0.29;
// Scale only at the texture boundary so small offshore wakes survive half-float storage.
const float STORED_UNITS_PER_METRE = 1000.0;
const float DRIVE_PER_METRE = 0.30;

bool in_window(ivec2 cell, ivec2 origin, ivec2 size) {
    ivec2 offset = cell - origin;
    return all(greaterThanEqual(offset, ivec2(0))) && all(lessThan(offset, size));
}

vec3 previous_at(ivec2 cell, ivec2 size) {
    if (step.has_history == 0 || !in_window(cell, step.last_origin, size)
            || !in_window(cell, step.origin, size)) return vec3(0.0);
    return imageLoad(previous_state, cell & (size - 1)).rgb / STORED_UNITS_PER_METRE;
}

// The coarse samples are nodes at the patch edges. Sample their texel centres.
vec4 water_at(ivec2 cell, ivec2 size) {
    vec2 fraction = (vec2(cell - step.origin) + 0.5) / vec2(size);
    vec2 nodes = vec2(textureSize(background, 0));
    return textureLod(background, (fraction * (nodes - 1.0) + 0.5) / nodes, 0.0);
}

// Jacobian of the shallow-water flux applied to (delta height, delta discharge).
vec3 flux(vec3 state, vec4 water, vec2 axis) {
    vec2 velocity = water.yz;
    float normal = dot(velocity, axis);
    float discharge = dot(state.yz, axis);
    return vec3(discharge, normal * state.yz + velocity * (discharge - normal * state.x)
            + axis * (step.gravity * max(water.x, 0.0) * state.x));
}

vec3 outward_flux(vec3 state, vec4 water, ivec2 cell, ivec2 size, ivec2 side, out float bed) {
    vec4 other_water = water_at(cell + side, size);
    bed = other_water.w;
    vec3 other = previous_at(cell + side, size);
    vec2 axis = vec2(side);
    if (other_water.x <= 0.0) {
        // A dry face reflects normal discharge and transmits no perturbation mass.
        other_water = water;
        other_water.yz = reflect(water.yz, axis);
        other = vec3(state.x, reflect(state.yz, axis));
        bed = water.w;
    }
    float speed = max(abs(dot(water.yz, axis)) + sqrt(step.gravity * water.x),
            abs(dot(other_water.yz, axis)) + sqrt(step.gravity * other_water.x));
    return 0.5 * (flux(state, water, axis) + flux(other, other_water, axis) - speed * (other - state));
}

float player_drive(ivec2 cell) {
    vec2 radial = ((vec2(cell) + 0.5) * step.cell_m - step.player_xz) / LEG_REACH_M;
    float falloff = max(0.0, 1.0 - dot(radial, radial));
    return DRIVE_PER_METRE * falloff * falloff * dot(radial, step.drive_velocity);
}

void main() {
    ivec2 local = ivec2(gl_GlobalInvocationID.xy);
    ivec2 size = imageSize(next_state);
    ivec2 cell = step.origin + local;
    vec4 water = water_at(cell, size);
    vec3 updated = vec3(0.0);
    if (water.x > 0.0) {
        vec3 state = previous_at(cell, size);
        float east, west, north, south;
        vec3 net = outward_flux(state, water, cell, size, ivec2(1, 0), east);
        net += outward_flux(state, water, cell, size, ivec2(-1, 0), west);
        net += outward_flux(state, water, cell, size, ivec2(0, 1), north);
        net += outward_flux(state, water, cell, size, ivec2(0, -1), south);
        vec2 bed_slope = vec2(east - west, north - south) / (2.0 * step.cell_m);
        vec3 source = vec3(1.0, water.yz) * player_drive(cell);
        source.yz -= step.gravity * state.x * bed_slope;
        updated = state + step.dt * (source - net / step.cell_m);
        if (step.pressure.x > 0.0) {
            vec2 p = (vec2(cell) + 0.5) * step.cell_m;
            updated.x += min(0.004, water.x * 0.08) * step.pressure.x *
                sin(dot(p, vec2(13.0, 8.2))) * cos(dot(p, vec2(-4.3, 10.0)));
        }
        ivec2 edge = min(local, size - 1 - local);
        float sponge = smoothstep(0.0, SPONGE_WIDTH_M, float(min(edge.x, edge.y)) * step.cell_m);
        updated *= exp(-step.dt * mix(EDGE_DECAY_PER_S, INTERIOR_DECAY_PER_S, sponge));
    }
    imageStore(next_state, cell & (size - 1), vec4(updated * STORED_UNITS_PER_METRE, 0.0));
}
