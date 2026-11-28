#[compute]
#version 450
layout(local_size_x = 8, local_size_y = 8) in;
layout(rgba16f, set = 0, binding = 0) uniform readonly image2D previous;
layout(rgba16f, set = 0, binding = 1) uniform writeonly image2D result;
layout(rgba16f, set = 0, binding = 2) uniform writeonly image2D previous_flow;
layout(std430, set = 0, binding = 3) buffer Deposits { ivec4 impacts[]; };
layout(push_constant, std430) uniform Tick {
    int transport, reset;
    float seconds, aspect;
} tick;

const float RETAINED_DEPTH = 0.31;
const float EVAPORATION_PER_SECOND = 0.073;

// RG carries momentum, so bilinear sampling and intersecting streams mix velocities by water mass.
vec3 at_depth(vec3 parcel, float depth) {
    return parcel * (depth / max(parcel.b, 0.000001));
}

vec3 deposit(ivec2 cell, ivec2 size) {
    vec3 parcel = tick.reset != 0 ? vec3(0.0) : imageLoad(previous, cell).rgb;
    imageStore(previous_flow, cell, vec4(parcel, 1.0));
    int index = cell.y * size.x + cell.x;
    parcel += vec3(impacts[index].xyz) / 65536.0;
    impacts[index] = ivec4(0);
    return at_depth(parcel, max(0.0, min(1.0, parcel.b) - EVAPORATION_PER_SECOND * tick.seconds));
}

vec3 outflow(vec3 parcel, ivec2 size, out float sideways) {
    vec2 velocity = parcel.rg / max(parcel.b, 0.000001);
    float runoff = max(0.0, parcel.b - RETAINED_DEPTH) * clamp(velocity.y * float(size.y) * tick.seconds, 0.0, 1.0);
    sideways = clamp(velocity.x / max(0.000001, velocity.y) * float(size.x) / (tick.aspect * float(size.y)), -1.0, 1.0);
    return at_depth(parcel, runoff);
}

vec3 drain(ivec2 cell, ivec2 size) {
    vec3 stored = imageLoad(previous, cell).rgb;
    float sideways;
    vec3 parcel = stored - outflow(stored, size, sideways);
    for (int dx = -1; dx <= 1 && cell.y > 0; dx++) {
        ivec2 source = cell + ivec2(dx, -1);
        if (source.x < 0 || source.x >= size.x) continue;
        vec3 flux = outflow(imageLoad(previous, source).rgb, size, sideways);
        parcel += flux * max(0.0, 1.0 - abs(float(dx) + sideways));
    }
    return at_depth(parcel, min(parcel.b, 1.0));
}

void main() {
    ivec2 cell = ivec2(gl_GlobalInvocationID.xy);
    ivec2 size = imageSize(previous);
    if (any(greaterThanEqual(cell, size))) return;
    vec3 parcel = tick.transport == 0 ? deposit(cell, size) : drain(cell, size);
    imageStore(result, cell, vec4(parcel, 1.0));
}
