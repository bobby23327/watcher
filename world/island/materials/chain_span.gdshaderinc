uniform sampler2D chain_spans : filter_nearest, repeat_disable;
uniform bool chain_enabled = false;
uniform bool chain_tube = false;

void pose_chain(vec4 binding, inout vec3 vertex, inout vec3 normal) {
    int span = int(binding.x);
    vec3 a = texelFetch(chain_spans, ivec2(0, span), 0).xyz;
    vec3 b = texelFetch(chain_spans, ivec2(1, span), 0).xyz;
    vec3 bend = texelFetch(chain_spans, ivec2(2, span), 0).xyz;
    float t = chain_tube ? vertex.y + 0.5 : binding.y;
    vec3 along = normalize(b - a + bend * (4.0 - 8.0 * t));
    vec3 right = normalize(cross(along, vec3(0.0, 1.0, 0.0)));
    vec3 center = mix(a, b, t) + bend * (4.0 * t * (1.0 - t));
    if (chain_tube) {
        vertex.y = 0.0;
        mat3 tube_frame = mat3(right, along, cross(right, along));
        vertex = center + tube_frame * vertex;
        normal = tube_frame * normal;
    } else {
        if (binding.z < 0.5) right = cross(right, along);
        mat3 ring_frame = mat3(right, cross(along, right), along);
        vertex = center + ring_frame * vertex;
        normal = ring_frame * normal;
    }
}
