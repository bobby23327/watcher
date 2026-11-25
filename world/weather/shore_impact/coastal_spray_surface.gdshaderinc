uniform sampler2D spray_density : repeat_disable, filter_linear;
uniform sampler2D spray_flow : repeat_disable, filter_linear;
uniform sampler2D spray_light_positive : repeat_disable, filter_linear;
uniform sampler2D spray_light_negative : repeat_disable, filter_linear;
#ifndef COASTAL_HALF_PASS
#ifdef COASTAL_REPLAY_OPAQUE_DEPTH
uniform sampler2D opaque_depth : repeat_disable, filter_nearest;
#else
uniform sampler2D opaque_depth : hint_depth_texture, repeat_disable, filter_nearest;
#endif
#endif
uniform sampler2D coastal_wind_field : repeat_disable, filter_linear;
uniform sampler2D coastal_events : repeat_disable, filter_nearest;
uniform bool fixed_coastal_cells = false;
uniform bool has_coastal_wind = false;
uniform mat4 coast_from_world;
uniform vec2 spray_wind_mps;
uniform vec3 coastal_sky_fill = vec3(0.31, 0.39, 0.43);
uniform float impact_clock;
uniform float spray_activity = 1.0;

const int COLUMN = 0;
const int PILE_RING = 1;
const int MIST = 2;
const float GRAVITY_MPS2 = 9.81;
const float LAST_FRAME = 15.0;
const float TILE_PIXELS = 128.0;
const float ATLAS_SIDE = 8.0;
const float FRAMES_PER_ROW = 4.0;
const float FLOW_UV_RANGE = 0.5;
const vec3 WORLD_UP = vec3(0.0, 1.0, 0.0);
const vec2 OVERHEAD_AXIS_BLEND = vec2(0.035, 0.16);

varying flat int lane;
varying flat float seed;
varying flat float life;
varying flat float strength;
varying flat vec3 sheet_right;
varying flat vec3 sheet_up;
varying flat vec3 sheet_front;
varying vec3 positive_light;
varying vec3 negative_light;
varying float above_launch;
varying vec2 sprite_coordinates;

float hash(float x) { return fract(sin(x * 78.233 + 31.871) * 43758.5453); }

vec3 local_wind(vec3 world) {
    vec2 velocity = spray_wind_mps;
    if (has_coastal_wind) {
        vec2 coast_xz = (coast_from_world * vec4(world, 1.0)).xz;
        vec2 uv = (clamp(coast_xz / 256.0 + vec2(0.5), vec2(0.0), vec2(1.0)) * 8.0 + 0.5) / 9.0;
        velocity = textureLod(coastal_wind_field, uv, 0.0).rg;
    }
    return inverse(mat3(coast_from_world)) * vec3(velocity.x, 0.0, velocity.y);
}

float duration(int part, float energy) {
    if (part == COLUMN) return mix(1.15, 2.6, energy);
    if (part == PILE_RING) return mix(0.65, 1.15, energy);
    if (part == MIST) return mix(1.3, 2.45, energy);
    return mix(0.70, 1.45, energy);
}

vec3 flight(vec3 initial, vec3 terminal, float drag, float age) {
    float inertia = (1.0 - exp(-drag * age)) / drag;
    return initial * inertia + terminal * (age - inertia);
}

vec3 spray_offset(vec2 uv, vec3 outward, vec3 right, vec3 up, vec3 wind, float age) {
    vec2 plane = vec2(uv.x - 0.5, 0.97 - uv.y);
    if (lane == COLUMN) {
        vec2 size = mix(vec2(1.5, 1.6), vec2(5.2, 7.4), strength);
        return right * plane.x * size.x + up * plane.y * size.y + wind * (0.022 * age * age * max(0.0, plane.y));
    }
    if (lane == PILE_RING) {
        vec2 ring = uv - 0.5;
        float radius = (0.22 + 1.25 * life) * mix(0.8, 1.4, strength);
        return vec3(2.0 * radius * ring.x, 0.07 + 0.25 * sin(PI * life), 2.0 * radius * ring.y);
    }
    vec3 tangent = vec3(outward.z, 0.0, -outward.x);
    vec3 scatter = outward * (hash(seed + float(lane)) - 0.32) + tangent * (hash(seed + float(lane) * 2.0) - 0.5);
    if (lane == MIST) {
        vec3 travel = flight(scatter + vec3(0.0, 5.2 * strength, 0.0), wind + vec3(0.0, -0.4, 0.0), 1.1, age);
        vec2 size = vec2(1.2 + 2.6 * life, 0.65 + 1.5 * life) * (0.5 + strength);
        return travel + right * plane.x * size.x + up * (0.5 - uv.y) * size.y;
    }
    float speed = mix(2.6, 7.9, strength) * mix(0.76, 1.18, hash(seed + float(lane) * 5.0));
    vec3 travel = flight(speed * (scatter + vec3(0.0, 1.0, 0.0)), wind + vec3(0.0, -GRAVITY_MPS2 / 0.46, 0.0), 0.46, age);
    return travel + (right * plane.x + up * (0.5 - uv.y) * 1.7) * mix(0.06, 0.12, strength);
}

vec4 fixed_hit(vec4 custom, vec3 origin, vec3 vertical, vec3 eye) {
    vec4 hit = texelFetch(coastal_events, ivec2(floor(custom.xy + 128.0)), 0);
    float distance_m = distance(eye, origin + vertical * hit.g);
    if ((lane == MIST && (distance_m >= 55.0 || hit.b <= 0.40)) ||
        (lane > MIST && (distance_m >= 25.0 || hit.b <= 0.22))) hit.b = 0.0;
    return hit;
}

mat3 spray_frame(vec3 front, vec3 outward) {
    vec3 horizon = cross(WORLD_UP, front);
    float horizontal = length(horizon);
    if (horizontal >= OVERHEAD_AXIS_BLEND.y) {
        vec3 right = horizon / horizontal;
        return mat3(right, cross(front, right), front);
    }
    // At the zenith gravity has no screen projection. The shore tangent stays fixed when the camera rolls.
    vec3 tangent = cross(WORLD_UP, outward);
    vec3 reference = normalize(tangent - front * dot(front, tangent));
    vec3 up = cross(front, reference);
    float angle = horizontal > OVERHEAD_AXIS_BLEND.x ? atan(dot(horizon, up), dot(horizon, reference)) : 0.0;
    angle *= smoothstep(OVERHEAD_AXIS_BLEND.x, OVERHEAD_AXIS_BLEND.y, horizontal);
    vec3 right = cos(angle) * reference + sin(angle) * up;
    return mat3(right, cross(front, right), front);
}

void vertex() {
    lane = int(INSTANCE_CUSTOM.z + 0.5);
    vec3 origin = MODEL_MATRIX[3].xyz;
    vec4 hit = fixed_coastal_cells ? fixed_hit(INSTANCE_CUSTOM, origin, MODEL_MATRIX[1].xyz, INV_VIEW_MATRIX[3].xyz)
        : vec4(INSTANCE_CUSTOM.x, 0.0, INSTANCE_CUSTOM.y, 0.0);
    float birth = hit.r;
    origin += MODEL_MATRIX[1].xyz * hit.g;
    strength = hit.b;
    float age = impact_clock - birth;
    life = clamp(age / duration(lane, strength), 0.0, 1.0);
    seed = fract(INSTANCE_CUSTOM.w + hash(floor(birth * 7.0)));
    POSITION = vec4(-2.0, -2.0, 0.0, 1.0);
    if (strength > 0.0 && age >= 0.0 && life < 1.0 && spray_activity > 0.0) {
        vec3 outward = normalize(MODEL_MATRIX[2].xyz);
        vec3 front = normalize(INV_VIEW_MATRIX[2].xyz);
        mat3 frame = lane == PILE_RING ? mat3(1.0) : spray_frame(front, outward);
        sprite_coordinates = lane == COLUMN || lane == MIST ? UV : UV2;
        vec3 offset = spray_offset(sprite_coordinates, outward, frame[0], frame[1], local_wind(origin), age);
        VERTEX = (VIEW_MATRIX * vec4(origin + offset, 1.0)).xyz;
        sheet_right = mat3(VIEW_MATRIX) * frame[0];
        sheet_up = mat3(VIEW_MATRIX) * frame[1];
        sheet_front = mat3(VIEW_MATRIX) * frame[2];
        above_launch = offset.y;
        POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
    }
}

vec2 sprite_uv(float frame, vec2 uv, float variant) {
    vec2 tile = vec2(mod(frame, FRAMES_PER_ROW), floor(frame / FRAMES_PER_ROW));
    tile += FRAMES_PER_ROW * vec2(mod(variant, 2.0), floor(variant / 2.0));
    return (tile + clamp(uv, vec2(0.5 / TILE_PIXELS), vec2(1.0 - 0.5 / TILE_PIXELS))) / ATLAS_SIDE;
}

float column_density(vec2 uv, out vec3 positive, out vec3 negative) {
    float frame = life * LAST_FRAME;
    float first = floor(frame), fraction = fract(frame), variant = floor(seed * 4.0);
    vec2 flow = (texture(spray_flow, sprite_uv(first, uv, variant)).rg - 0.5) * FLOW_UV_RANGE;
    float next = min(first + 1.0, LAST_FRAME);
    vec2 next_flow = (texture(spray_flow, sprite_uv(next, uv, variant)).rg - 0.5) * FLOW_UV_RANGE;
    vec2 earlier = sprite_uv(first, uv - fraction * flow, variant);
    vec2 later = sprite_uv(next, uv + (1.0 - fraction) * next_flow, variant);
    vec2 densities = vec2(texture(spray_density, earlier).r, texture(spray_density, later).r);
    vec2 weighted = densities * vec2(1.0 - fraction, fraction);
    float density = weighted.x + weighted.y;
    vec2 weights = weighted / max(density, 0.001);
    positive = texture(spray_light_positive, earlier).rgb * weights.x + texture(spray_light_positive, later).rgb * weights.y;
    negative = texture(spray_light_negative, earlier).rgb * weights.x + texture(spray_light_negative, later).rgb * weights.y;
    return density;
}

float ring_density(vec2 uv) {
    vec2 p = uv - 0.5;
    float angle = atan(p.y, p.x);
    float curl = sin(5.0 * angle + 17.0 * seed + life * 3.0) + 0.45 * sin(11.0 * angle + 9.0 * seed);
    float band = abs(length(p) - (0.39 + 0.028 * curl));
    return (1.0 - smoothstep(0.007, 0.06, band)) * smoothstep(-1.2, 0.2, curl + 0.58);
}

#ifndef COASTAL_HALF_PASS
float sheet_depth_fade(vec2 screen, float front_z, mat4 inv_projection) {
    float depth = textureLod(opaque_depth, screen, 0.0).r;
    vec4 hit = inv_projection * vec4(screen * 2.0 - 1.0, mix(CLIP_SPACE_FAR, 1.0, depth), 1.0);
    return smoothstep(0.0, 0.26, front_z - hit.z / max(hit.w, 0.000001));
}

#endif

void fragment() {
    positive_light = vec3(0.65, 0.88, 0.72);
    negative_light = vec3(0.65, 0.44, 0.57);
    float density;
    if (lane == COLUMN) density = column_density(sprite_coordinates, positive_light, negative_light);
    else if (lane == PILE_RING) density = ring_density(sprite_coordinates);
    else if (lane == MIST) {
        float blend_frame = 6.0 + 7.0 * life;
        density = 0.20 * texture(spray_density, sprite_uv(floor(blend_frame), sprite_coordinates, floor(seed * 4.0))).r;
    } else density = 1.0 - smoothstep(0.04, 0.25, dot(sprite_coordinates - 0.5, sprite_coordinates - 0.5));
    float envelope = smoothstep(0.0, 0.055, life) * (1.0 - smoothstep(0.69, 1.0, life));
    float soft_water = smoothstep(-0.09, 0.12, above_launch);
    ALPHA = density * envelope * spray_activity * soft_water;
#ifndef COASTAL_HALF_PASS
    ALPHA *= sheet_depth_fade(SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX);
#endif
    if (ALPHA < 0.002) discard;
    ALBEDO = mix(vec3(0.61, 0.77, 0.76), vec3(0.86, 0.92, 0.93), density);
    EMISSION = ALBEDO * coastal_sky_fill * mix(0.45, 0.95, positive_light.y);
}

void light() {
    vec3 direction = vec3(dot(LIGHT, sheet_right), dot(LIGHT, sheet_up), dot(LIGHT, sheet_front));
    vec3 response = mix(negative_light, positive_light, step(vec3(0.0), direction));
    float scatter = dot(direction * direction, response);
    float transmission = pow(max(0.0, -dot(VIEW, LIGHT)), 4.0) * (1.0 - 0.55 * ALPHA);
    DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (scatter + 0.32 * transmission) / PI;
}
