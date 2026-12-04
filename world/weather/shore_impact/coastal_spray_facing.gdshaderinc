const vec2 SPRAY_SHORE_BIAS = vec2(0.20, 0.34);
const vec2 GRAVITY_ROLL_BLEND = vec2(0.10, 0.96);
const float SIDE_CURTAIN_WIDTH = 0.68;
const float OVERHEAD_CURTAIN_DEPTH = 0.42;

float column_pivot_height(float height_m) { return 0.35 * sin(PI * life) * height_m; }

float projected_sheet_height(mat3 frame) {
    return length(vec2(frame[1].y, OVERHEAD_CURTAIN_DEPTH * frame[2].y));
}

// Convex 3D shell arch turns flat sprite quads into curved volumetric domes across both width and height.
float sheet_dome_arch(vec2 uv, float waterline_v) {
    float across = clamp(2.0 * uv.x - 1.0, -1.0, 1.0);
    float tip = clamp((waterline_v - uv.y) / max(waterline_v, 0.01), 0.0, 1.0);
    return (1.0 - across * across) * sin(PI * clamp(0.14 + 0.86 * tip, 0.0, 1.0)) - 0.30;
}

// Analytical surface normal tilt matching the curved 3D shell so sunlight sculpts across each plume.
vec2 sheet_shell_tilt(vec2 uv, float waterline_v, float strength_scale) {
    float across = clamp(2.0 * uv.x - 1.0, -1.0, 1.0);
    float tip = clamp((waterline_v - uv.y) / max(waterline_v, 0.01), 0.0, 1.0);
    return vec2(across * 0.50, (tip - 0.42) * 0.32) * strength_scale;
}

mat3 water_card_frame(vec3 anchor, vec3 outward, float layer, mat4 inv_view, mat4 projection) {
    vec3 ray = projection[3].w == 0.0 ? inv_view[3].xyz - anchor : inv_view[2].xyz;
    vec3 to_eye = dot(ray, ray) > 0.0001 ? normalize(ray) : inv_view[2].xyz;
    float variation = fract(seed + layer * 0.618034);
    vec3 tangent = cross(WORLD_UP, outward);
    vec3 bias = outward * mix(SPRAY_SHORE_BIAS.x, SPRAY_SHORE_BIAS.y, variation);
    vec3 front = normalize(to_eye + bias + tangent * ((variation - 0.5) * 0.14));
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

// Anchor the lower waterline along the cliff tangent when viewing front/oblique so wide bases hug the wave
// and rock contour, while transitioning smoothly to the view-assisted 3D crown higher up and from side angles.
vec3 conformal_sheet_right(mat3 frame, vec3 outward, vec2 uv, float waterline_v, float max_anchor) {
    vec3 cliff_tangent = cross(WORLD_UP, outward);
    float front = dot(frame[2], outward);
    if (dot(cliff_tangent, frame[0]) < 0.0) cliff_tangent = -cliff_tangent;
    float root = smoothstep(waterline_v - 0.42, waterline_v, uv.y);
    float facing = smoothstep(0.18, 0.72, abs(front)) * (1.0 - smoothstep(0.58, 0.90, abs(frame[2].y)));
    return normalize(mix(frame[0], cliff_tangent, max_anchor * root * facing));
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
    vec3 right = conformal_sheet_right(frame, outward, uv, ATLAS_WATERLINE_V, 0.58);
    // Rotate the image around the moving liquid while bowing the shell into a 3D convex curtain.
    vec3 physical = surge_offset(uv, outward, wind, age, life);
    float curl = dot(physical - center, outward) * smoothstep(0.35, 0.92, abs(frame[2].y));
    float dome = mix(0.28, 0.92, throw_scale) * sheet_dome_arch(uv, ATLAS_WATERLINE_V);
    return physical + curl * (frame[2] - outward) + frame[2] * dome
        + delta.x * (right * width - cross(WORLD_UP, outward))
        + delta.y * (frame[1] * height - WORLD_UP);
}
