shader_type spatial;
render_mode skip_vertex_transform, cull_disabled, depth_draw_never;

uniform vec2 wind;
uniform float fall_speed = 14.0;

const float APPROACH_SECONDS = 0.025;
const float GRAVITY_MPS2 = 9.81;
const float MIN_BEAD_PIXELS = 1.5;
varying flat float part;
varying flat float strength;

mat3 drop_basis(vec3 velocity) {
    float speed_sq = dot(velocity, velocity);
    vec3 along = speed_sq > 0.000001 ? velocity * inversesqrt(speed_sq) : vec3(0.0, 1.0, 0.0);
    vec3 reference = abs(along.y) < 0.9 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
    vec3 side = normalize(cross(along, reference));
    return mat3(side, along, cross(side, along));
}

vec3 crown_lobe(vec3 vertex, float age, float seed, float wood, inout vec3 normal, out float alpha) {
    float energy = mix(0.65, 1.25, seed);
    float duration = mix(0.105, 0.085 * energy, wood);
    float t = clamp(age / duration, 0.0, 1.0);
    float radius = mix(0.012, 0.058, t) * mix(1.0, 0.66 * energy, wood);
    float a = seed * TAU;
    mat2 turn = mat2(vec2(cos(a), sin(a)), vec2(-sin(a), cos(a)));
    vec2 rim = turn * vertex.xz;
    float lift = (4.0 * t * (1.0 - t)) * mix(0.034, 0.021 * energy, wood);
    vec2 extent = radius * vec2(1.0, mix(1.0, 0.55, wood));
    vec2 lateral_normal = (turn * normal.xz) / extent;
    normal = normalize(vec3(lateral_normal.x, normal.y / max(lift, 0.00001), lateral_normal.y));
    alpha = age >= 0.0 ? (1.0 - t) * mix(0.70, 0.76 * energy, wood) : 0.0;
    return vec3(rim.x * extent.x, vertex.y * lift + 0.002, rim.y * extent.y);
}

vec3 stone_bead(float age, float seed, float index, out vec3 velocity, out vec2 size_m, out float alpha) {
    float angle = TAU * fract(seed + index * 0.382 + 0.08 * sin(seed * 35.0 + index));
    float flight = mix(0.16, 0.24, fract(seed * 17.3 + index * 0.37));
    float t = clamp(age / flight, 0.0, 1.0);
    float radius = 0.012 + t * 0.11;
    float peak = 0.125 * GRAVITY_MPS2 * flight * flight;
    velocity = vec3(0.11 * cos(angle), 4.0 * peak * (1.0 - 2.0 * t), 0.11 * sin(angle)) / flight;
    size_m = vec2(0.013, 0.020) * mix(0.75, 1.4, fract(seed * 13.7 + index));
    alpha = age >= 0.0 ? (1.0 - smoothstep(0.60, 1.0, t)) * 0.9 : 0.0;
    return vec3(cos(angle) * radius, 4.0 * t * (1.0 - t) * peak + 0.004, sin(angle) * radius);
}

vec3 timber_bead(float age, float seed, float index, mat3 frame, out vec3 velocity, out vec2 size_m, out float alpha) {
    float bead = fract(seed * 13.73 + index * 0.618);
    float energy = mix(0.65, 1.25, seed);
    float launch = 0.010 + bead * 0.012;
    float flight = mix(0.080, 0.158, bead) * energy;
    float seconds = clamp(age - launch, 0.0, flight);
    float angle = TAU * fract(seed + index * 0.382 + 0.10 * sin(seed * 35.0 + index));
    vec3 direction = frame[0] * cos(angle) + frame[2] * sin(angle) * 0.53;
    vec3 jet = direction * mix(0.27, 0.62, bead) * energy + frame[1] * (0.5 * GRAVITY_MPS2 * flight);
    vec3 air = vec3(wind.x, 0.0, wind.y);
    vec3 acceleration = -frame[1] * GRAVITY_MPS2 + (air - frame[1] * dot(air, frame[1])) * 0.38;
    velocity = jet + acceleration * seconds;
    float diameter = mix(0.005, 0.013, bead) * energy;
    size_m = diameter * vec2(0.85, 1.0 + 0.45 * length(velocity));
    alpha = smoothstep(0.0, 0.009, seconds) * (1.0 - smoothstep(0.72, 1.0, seconds / flight));
    return frame[1] * 0.003 + direction * 0.011 + (jet + 0.5 * acceleration * seconds) * seconds;
}

vec2 filtered_size(vec2 diameter, float pixel_m, float axis_to_eye, inout float alpha) {
    vec2 drawn = max(diameter, vec2(MIN_BEAD_PIXELS * pixel_m));
    // The projected area depends on the angle between the flight axis and the viewing ray.
    float cosine_sq = axis_to_eye * axis_to_eye;
    float real_length = sqrt(mix(diameter.y * diameter.y, diameter.x * diameter.x, cosine_sq));
    float drawn_length = sqrt(mix(drawn.y * drawn.y, drawn.x * drawn.x, cosine_sq));
    alpha *= (diameter.x * real_length) / max(drawn.x * drawn_length, 0.0000001);
    return drawn;
}

vec3 drop_center(vec4 hit, float index, mat3 frame, out vec3 velocity, out vec2 diameter, out float alpha) {
    float age = hit.r - APPROACH_SECONDS;
    if (index < 0.5) {
        velocity = vec3(wind.x, -fall_speed, wind.y);
        diameter = vec2(0.007, 0.056);
        alpha = age < 0.0 ? 0.52 : 0.0;
        return velocity * min(age, 0.0);
    }
    if (hit.g > 0.5) return timber_bead(age, hit.b, index, frame, velocity, diameter, alpha);
    vec3 local_center = stone_bead(age, hit.b, index, velocity, diameter, alpha);
    velocity = frame * velocity;
    return frame * local_center;
}

vec3 shape_drop(vec3 local_vertex, mat3 axes, vec2 diameter, vec3 center_view,
        mat4 projection, float viewport_height, inout vec3 normal, inout float alpha) {
    float clip_w = (projection * vec4(center_view, 1.0)).w;
    float pixel_m = 2.0 * abs(clip_w) / (abs(projection[1][1]) * viewport_height);
    vec3 eye_ray = projection[3][3] == 0.0 ? -center_view / max(length(center_view), 0.00001) : vec3(0.0, 0.0, 1.0);
    vec2 drawn = filtered_size(diameter, pixel_m, dot(axes[1], eye_ray), alpha);
    vec3 scale = drawn.xyx;
    normal = normalize(axes * (normal / scale));
    return center_view + axes * (local_vertex * scale);
}

void vertex() {
    part = UV2.x;
    mat3 frame = mat3(normalize(MODEL_MATRIX[0].xyz), normalize(MODEL_MATRIX[1].xyz), normalize(MODEL_MATRIX[2].xyz));
    float alpha;
    vec3 point;
    vec3 normal = NORMAL;
    if (part > 0.5 && part < 1.5) {
        vec3 lobe = crown_lobe(VERTEX, INSTANCE_CUSTOM.r - APPROACH_SECONDS, INSTANCE_CUSTOM.b, INSTANCE_CUSTOM.g, normal, alpha);
        point = (VIEW_MATRIX * vec4(MODEL_MATRIX[3].xyz + frame * lobe, 1.0)).xyz;
        normal = mat3(VIEW_MATRIX) * frame * normal;
    } else {
        vec2 diameter;
        vec3 velocity;
        vec3 offset = drop_center(INSTANCE_CUSTOM, part, frame, velocity, diameter, alpha);
        point = (VIEW_MATRIX * vec4(MODEL_MATRIX[3].xyz + offset, 1.0)).xyz;
        point = shape_drop(VERTEX, mat3(VIEW_MATRIX) * drop_basis(velocity), diameter, point, PROJECTION_MATRIX, VIEWPORT_SIZE.y, normal, alpha);
    }
    strength = alpha * (1.0 - smoothstep(5.0, 7.0, length(MODELVIEW_MATRIX[3].xyz)));
    NORMAL = normal;
    VERTEX = point;
    POSITION = strength > 0.0 ? PROJECTION_MATRIX * vec4(point, 1.0) : vec4(0.0, 0.0, 0.0, 1.0);
}

void fragment() {
    bool crown = part > 0.5 && part < 1.5;
    // The open crown is double-sided. A closed drop contributes exactly one visible surface.
    if (!crown && !FRONT_FACING) discard;
    float film = (0.25 + 0.70 * UV.y) * smoothstep(0.0, 0.16, min(UV.x, 1.0 - UV.x));
    ALPHA = strength * (crown ? film : 1.0);
    ALBEDO = vec3(0.51, 0.62, 0.71);
}

void light() {
    vec3 incident = LIGHT_COLOR * ATTENUATION;
    float scatter = LIGHT_IS_DIRECTIONAL ? 0.65 : 1.80;
    if (part < 0.5 || part > 1.5) {
        scatter *= 0.52 + 0.35 * max(0.0, dot(NORMAL, LIGHT));
        vec3 halfway = LIGHT + VIEW;
        float glint = max(0.0, dot(NORMAL, halfway) / max(length(halfway), 0.00001));
        SPECULAR_LIGHT += incident * 0.70 * pow(glint, 12.0);
    }
    DIFFUSE_LIGHT += incident * scatter;
}
