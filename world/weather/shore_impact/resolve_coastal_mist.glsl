#[compute]
#version 450
#include "res://world/weather/shore_impact/coastal_mist_grid.gdshaderinc"

layout(local_size_x = 8, local_size_y = 4, local_size_z = 4) in;
layout(set = 0, binding = 0, std430) buffer Accumulator { uint density[]; };
layout(set = 0, binding = 1, std430) buffer Tiles { uint tiles[]; };
layout(set = 0, binding = 2, r16f) uniform writeonly image3D fog_density;

const float DENSE_CORE_LIMIT_PER_M = 0.68;
shared uint flags;

void main() {
    ivec3 grid = imageSize(fog_density);
    if (gl_LocalInvocationIndex == 0u) {
        uint tile = mist_grid_index(ivec3(gl_WorkGroupID), grid / MIST_TILE_SIZE);
        flags = tiles[tile];
        tiles[tile] = (flags & MIST_CURRENT_TILE) != 0u ? MIST_PREVIOUS_TILE : 0u;
    }
    barrier();
    if (flags == 0u) return;
    ivec3 at = ivec3(gl_GlobalInvocationID);
    uint index = mist_grid_index(at, grid);
    uint packed = (flags & MIST_CURRENT_TILE) != 0u ? density[index] : 0u;
    if (packed != 0u) density[index] = 0u;
    // Retain additive overlap at low density with a soft ceiling for a long run of simultaneous strikes.
    float sum_m = float(packed) / MIST_DENSITY_UNITS;
    imageStore(fog_density, at, vec4(sum_m / (1.0 + sum_m / DENSE_CORE_LIMIT_PER_M)));
}
