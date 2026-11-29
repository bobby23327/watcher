uniform sampler2D hill_coast_shapes : filter_nearest, repeat_disable;
uniform int hill_coast_count = 0;

vec2 ocean_hill_coast_offset(vec2 chart_xz, vec4 shape) {
    vec2 local = chart_xz - shape.xy;
    vec2 extent = max(vec2(shape.z, -shape.z), vec2(0.0));
    return local - clamp(local, -extent, extent);
}

float ocean_hill_shore_weight(float t) {
    t = clamp(t, 0.0, 1.0);
    float u = min(t, 1.0 - t);
    float weight = u * u * u * (10.0 + u * (6.0 * u - 15.0));
    return t <= 0.5 ? weight : 1.0 - weight;
}

vec3 ocean_hill_coast_mask(vec2 chart_xz, float fade_radius) {
    vec3 total = vec3(1.0, 0.0, 0.0);
    for (int i = 0; i < hill_coast_count; i++) {
        vec4 shape = texelFetch(hill_coast_shapes, ivec2(i, 0), 0);
        vec2 outside = ocean_hill_coast_offset(chart_xz, shape);
        float square = dot(outside, outside), reach = shape.w + fade_radius;
        if (square <= shape.w * shape.w) return vec3(0.0);
        if (square >= reach * reach) continue;
        float radius = sqrt(square), t = (radius - shape.w) / fade_radius;
        float weight = ocean_hill_shore_weight(t);
        float edge = t * (1.0 - t);
        vec2 gradient = outside * (30.0 * edge * edge / (fade_radius * radius));
        total = weight * total + total.x * vec3(0.0, gradient);
    }
    return total;
}

vec3 ocean_hill_coast_boundary(vec2 chart_xz, float reach) {
    const float join_m = 8.0;
    vec3 edge = vec3(reach + 2.0 * join_m, 0.0, 0.0);
    for (int i = 0; i < hill_coast_count; i++) {
        vec4 shape = texelFetch(hill_coast_shapes, ivec2(i, 0), 0);
        vec2 offset = ocean_hill_coast_offset(chart_xz, shape);
        float square = dot(offset, offset);
        if (square <= shape.w * shape.w) return vec3(0.0);
        float radius = shape.w + edge.x + join_m;
        if (square >= radius * radius) continue;
        float len = sqrt(square);
        vec3 candidate = vec3(len - shape.w, offset / len);
        if (candidate.x <= edge.x - join_m) {
            edge = candidate;
            continue;
        }
        float blend = clamp(0.5 + (edge.x - candidate.x) / (2.0 * join_m), 0.0, 1.0);
        edge = mix(edge, candidate, blend) - vec3(join_m * blend * (1.0 - blend), 0.0, 0.0);
        if (edge.x <= 0.0) return vec3(0.0);
    }
    return edge.x >= reach ? vec3(reach, 0.0, 0.0) : edge;
}

float ocean_hill_shore_integral(float t) {
    if (t <= 0.0) return 0.0;
    if (t >= 1.0) return t - 0.5;
    float u = min(t, 1.0 - t), u2 = u * u;
    float area = u2 * u2 * (2.5 + u * (u - 3.0));
    return t <= 0.5 ? area : t - 0.5 + area;
}

float ocean_hill_narrow_average(float t, float inner, float delta) {
    if (inner < 0.0) return ocean_hill_shore_integral(t) / delta;
    if (t > 1.0) return 1.0 - ocean_hill_shore_integral(1.0 - inner) / delta;
    float mid = t - 0.5 * delta, offset = 0.387298335 * delta;
    return (5.0 * (ocean_hill_shore_weight(mid - offset) + ocean_hill_shore_weight(mid + offset))
        + 8.0 * ocean_hill_shore_weight(mid)) / 18.0;
}

vec4 ocean_hill_shore_response(float distance_m, float height, float fade, vec2 slopes) {
    if (distance_m <= 0.0) return vec4(0.0);
    float t = distance_m / fade, magnitude = abs(height);
    float linear_height = max(0.0, slopes.y - slopes.x) * fade / 1.875;
    float w = ocean_hill_shore_weight(t), unit = clamp(t, 0.0, 1.0);
    float parabola = unit * (1.0 - unit), dw = 30.0 * parabola * parabola / fade;
    if (magnitude <= linear_height) return vec4(height * w, w, height * dw, w);
    float rise_slope = 0.999 * slopes.x, span = rise_slope * fade;
    float excess = magnitude - linear_height, delta = excess / span, inner = t - delta;
    if (inner >= 1.0) return vec4(height, 1.0, 0.0, 1.0);
    float lower = ocean_hill_shore_weight(inner);
    float integral = delta < 0.001 ? excess * ocean_hill_narrow_average(t, inner, delta)
        : span * (ocean_hill_shore_integral(t) - ocean_hill_shore_integral(inner));
    float reduced = linear_height * w + integral;
    float edge_slope = sign(height) * (linear_height * dw + rise_slope * (w - lower));
    return vec4(sign(height) * reduced, lower, edge_slope, reduced / magnitude);
}

vec4 ocean_hill_compose(vec4 physical, vec3 edge, float fade, vec2 slopes) {
    if (edge.x <= 0.0) return vec4(0.0);
    vec4 r = ocean_hill_shore_response(edge.x, physical.x, fade, slopes);
    return vec4(r.x, r.y * physical.yz + r.z * edge.yz, physical.w * r.w);
}
