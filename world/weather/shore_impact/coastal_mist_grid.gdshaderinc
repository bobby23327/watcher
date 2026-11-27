const ivec3 MIST_TILE_SIZE = ivec3(8, 4, 4);
const uint MIST_PREVIOUS_TILE = 1u;
const uint MIST_CURRENT_TILE = 2u;
const float MIST_DENSITY_UNITS = 8192.0;

uint mist_grid_index(ivec3 point, ivec3 size) {
    return uint((point.z * size.y + point.y) * size.x + point.x);
}
