#ifndef COASTAL_GRID
#define COASTAL_GRID
uniform vec4 coastal_grid = vec4(0.0, 0.0, 0.5, 0.5);

vec2 survey_uv(vec2 local_xz, ivec2 raster_size) {
    vec2 scale = coastal_grid.x > 0.0 ? coastal_grid.xy : 1.0 / vec2(raster_size);
    return local_xz * scale + coastal_grid.zw;
}
#endif
