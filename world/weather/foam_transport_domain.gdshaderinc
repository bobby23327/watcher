#include "res://world/weather/coastal_grid.gdshaderinc"

const float FOAM_DOMAIN_METERS = 256.0;
uniform sampler2D shore_distance : repeat_disable, filter_linear;

vec2 foam_field_uv(vec2 local_xz) {
    return local_xz / FOAM_DOMAIN_METERS + 0.5;
}

float surveyed_shore_distance(vec2 local_xz) {
    return textureLod(shore_distance, survey_uv(local_xz, textureSize(shore_distance, 0)), 0.0).r;
}
