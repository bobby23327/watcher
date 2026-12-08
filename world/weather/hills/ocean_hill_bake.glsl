#[compute]
#version 450
#include "res://world/weather/hills/ocean_hill_kernel.gdshaderinc"

layout(local_size_x = 8, local_size_y = 8) in;
layout(rgba16f, set = 0, binding = 0) uniform writeonly image3D field_texture;

struct Hill {
    vec4 center_inv_radius;
    vec4 heading_amplitude_shape;
    vec4 extent_type_velocity;
};

layout(std430, set = 0, binding = 1) readonly buffer Entities { Hill hills[]; };
layout(std430, set = 0, binding = 2) readonly buffer TileMasks { uvec2 masks[]; };
layout(std430, set = 0, binding = 3) readonly buffer Rolling { vec4 waves[4]; } rolling;
layout(push_constant, std430) uniform Bake {
    vec4 warp_mean;
    ivec4 destination;
} bake;

const float CELL = 4.0;

vec3 hill_sample(Hill hill, vec2 point) {
    vec2 delta = point - hill.center_inv_radius.xy;
    delta -= OCEAN_HILL_DOMAIN * floor(delta / OCEAN_HILL_DOMAIN + 0.5);
    if (dot(delta, delta) >= hill.extent_type_velocity.x * hill.extent_type_velocity.x) return vec3(0.0);
    return ocean_hill_kernel(delta, hill.center_inv_radius.zw, hill.heading_amplitude_shape);
}

vec3 accumulate_candidates(uint mask, int first, vec2 warped) {
    vec3 result = vec3(0.0);
    while (mask != 0u) {
        int index = findLSB(mask);
        result += hill_sample(hills[first + index], warped);
        mask &= mask - 1u;
    }
    return result;
}

vec3 accumulate_rolling(vec2 warped) {
    vec3 result = vec3(0.0);
    for (int i = 0; i < 4; i++) {
        vec4 wave = rolling.waves[i];
        if (wave.z == 0.0) continue;
        float theta = dot(wave.xy, warped) + wave.w;
        result.x += wave.z * cos(theta);
        result.yz -= (wave.z * sin(theta)) * wave.xy;
    }
    return result;
}

vec4 nearest_half(vec4 value) {
    // Some storage-image conversions truncate. Publish the same ties-to-even nodes as System.Half.
    const float min_normal = 1.0 / 16384.0, subnormal_scale = 16777216.0;
    uvec4 bits = floatBitsToUint(value);
    uvec4 nearest = (bits + 0xfffu + ((bits >> 13u) & 1u)) & 0xffffe000u;
    vec4 subnormal = roundEven(value * subnormal_scale) / subnormal_scale;
    return mix(uintBitsToFloat(nearest), subnormal, lessThan(abs(value), vec4(min_normal)));
}

void main() {
    ivec2 pixel = ivec2(gl_GlobalInvocationID.xy);
    ivec2 tile = pixel >> 4;
    uvec2 nearby = masks[tile.y * 32 + tile.x];
    vec3 field = vec3(-bake.warp_mean.w, 0.0, 0.0);
    bool has_rolling = any(notEqual(
        vec4(rolling.waves[0].z, rolling.waves[1].z, rolling.waves[2].z, rolling.waves[3].z), vec4(0.0)));
    bool has_entities = any(notEqual(nearby, uvec2(0u)));
    if (has_rolling || has_entities) {
        vec2 shear;
        vec2 chart = vec2(pixel) * CELL;
        vec2 warped = chart + ocean_hill_warp_offset(chart, bake.warp_mean.xyz, shear);
        vec3 local = has_rolling ? accumulate_rolling(warped) : vec3(0.0);
        if (has_entities)
            local += accumulate_candidates(nearby.x, 0, warped) + accumulate_candidates(nearby.y, 32, warped);
        field += ocean_hill_warp_gradient(local, shear);
    }
    // Wider datum steps keep most fixed-function interpolation in the low-magnitude residual.
    const float height_datum_m = 4.0;
    float datum = roundEven(field.x / height_datum_m) * height_datum_m;
    vec4 encoded = nearest_half(vec4(datum, field.yz, field.x - datum));
    imageStore(field_texture, ivec3(pixel, bake.destination.x), encoded);
}
