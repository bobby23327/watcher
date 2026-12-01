uniform sampler2D porch_wetness_map : repeat_disable, filter_linear;
uniform mat4 porch_from_model;
uniform vec2 porch_wetness_mapping = vec2(0.0);
varying vec2 porch_wetness_uv;

vec2 project_porch_wetness(vec3 model_point) {
    if (porch_wetness_mapping.x == 0.0) return vec2(0.0);
    vec2 metres = (porch_from_model * vec4(model_point, 1.0)).xz;
    return metres * porch_wetness_mapping.x + vec2(0.5);
}

vec2 porch_ground_water(vec2 surface_water) {
    if (porch_wetness_mapping.x == 0.0) return surface_water;
    vec2 edge = min(porch_wetness_uv, vec2(1.0) - porch_wetness_uv);
    float blend = smoothstep(0.0, porch_wetness_mapping.y, min(edge.x, edge.y));
    if (blend <= 0.0) return surface_water;
    return mix(surface_water, texture(porch_wetness_map, porch_wetness_uv).rg, blend);
}
