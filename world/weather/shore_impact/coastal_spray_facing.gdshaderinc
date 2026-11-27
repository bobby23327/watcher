const vec2 SPRAY_SHORE_BIAS = vec2(0.12, 0.22);
const vec2 GRAVITY_ROLL_BLEND = vec2(0.10, 0.96);
const float SIDE_CURTAIN_WIDTH = 0.68;
const float OVERHEAD_CURTAIN_DEPTH = 0.38;

float column_pivot_height(float height_m) { return 0.35 * sin(PI * life) * height_m; }

float projected_sheet_height(mat3 frame) {
    return length(vec2(frame[1].y, OVERHEAD_CURTAIN_DEPTH * frame[2].y));
}

mat3 water_card_frame(vec3 anchor, vec3 outward, float layer, mat4 inv_view, mat4 projection) {
    vec3 ray = projection[3].w == 0.0 ? inv_view[3].xyz - anchor : inv_view[2].xyz;
    vec3 to_eye = dot(ray, ray) > 0.0001 ? normalize(ray) : inv_view[2].xyz;
    float variation = fract(seed + layer * 0.618034);
    vec3 tangent = cross(WORLD_UP, outward);
    vec3 bias = outward * mix(SPRAY_SHORE_BIAS.x, SPRAY_SHORE_BIAS.y, variation);
    vec3 front = normalize(to_eye + bias + tangent * ((variation - 0.5) * 0.10));
    vec3 horizon = cross(WORLD_UP, front);
    float horizontal = length(horizon);
    if (horizontal >= GRAVITY_ROLL_BLEND.y) {
        vec3 right = horizon / horizontal;
        return mat3(right, cross(front, right), front);
    }
    // At the zenith, screen right carries the camera smoothly through a pitch orbit.
    vec3 reference = abs(dot(front, inv_view[0].xyz)) < 0.98 ? inv_view[0].xyz : cross(inv_view[1].xyz, front);
    vec3 right = normalize(reference - front * dot(front, reference));
    vec3 up = cross(front, right);
    float twist = atan(dot(horizon, up), dot(horizon, right) + 1e-7) * smoothstep(GRAVITY_ROLL_BLEND.x, GRAVITY_ROLL_BLEND.y, horizontal);
    right = right * cos(twist) + up * sin(twist);
    return mat3(right, cross(front, right), front);
}

vec3 view_curtain_offset(vec2 uv, vec3 origin, vec3 outward, vec3 wind, float age,
        mat4 inv_view, mat4 projection, out mat3 frame) {
    vec2 lip = baked_lip_uv(0.5, life);
    vec2 pivot = wing_lip_uv(vec2(lip.x, mix(ATLAS_WATERLINE_V, lip.y, 0.56)), life);
    vec3 center = surge_offset(pivot, outward, wind, age, life);
    frame = water_card_frame(origin + center, outward, float(lane), inv_view, projection);
    vec2 dimensions = surge_dimensions();
    vec2 delta = surge_plane(uv, dimensions) - surge_plane(pivot, dimensions);
    float front = dot(frame[2], outward);
    float width = mix(SIDE_CURTAIN_WIDTH, 1.0, front * front);
    float height = projected_sheet_height(frame);
    // Rotate the image around the moving liquid. Roll, drift and gravity still use the shore trajectory.
    vec3 physical = surge_offset(uv, outward, wind, age, life);
    float curl = dot(physical - center, outward) * smoothstep(0.35, 0.92, abs(frame[2].y));
    return physical + curl * (frame[2] - outward) + delta.x * (frame[0] * width - cross(WORLD_UP, outward))
        + delta.y * (frame[1] * height - WORLD_UP);
}
