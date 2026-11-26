#include "res://world/weather/fft_sampling.gdshaderinc"
uniform sampler2D spray_density : repeat_disable, filter_linear;
uniform sampler2D spray_flow : repeat_disable, filter_linear;
uniform sampler2D spray_normal : hint_normal, repeat_disable, filter_linear;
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
#include "res://world/weather/coastal_grid.gdshaderinc"
uniform mat4 coast_from_world;
uniform vec2 spray_wind_mps;
uniform vec3 coastal_sky_fill = vec3(0.31, 0.39, 0.43);
uniform float impact_clock;
uniform float spray_activity = 1.0;
uniform sampler2D coastal_bed : hint_default_black, repeat_disable, filter_linear;
uniform float offshore_rise_m = 0.0;

const int COLUMN = 0;
const int PILE_RING = 1;
const int MIST = 2;
const float GRAVITY_MPS2 = 9.81;
const float LAST_FRAME = 15.0;
const float TILE_PIXELS = 128.0;
const float NORMAL_TILE_PIXELS = 64.0;
const vec2 NORMAL_FILTER_TEXELS = vec2(0.65, 1.65);
const float COLUMN_DIFFUSE_WRAP = 0.58;
const float COLUMN_RELIEF_WEIGHT = 0.64;
const float COLUMN_SKY_RELIEF = 0.28;
const vec2 SMALL_COLUMN_SIZE_M = vec2(1.4, 1.8);
const vec2 LARGE_COLUMN_SIZE_M = vec2(5.0, 7.7);
const float ATLAS_SIDE = 8.0;
const float FRAMES_PER_ROW = 4.0;
const float FLOW_UV_RANGE = 0.5;
const vec3 WORLD_UP = vec3(0.0, 1.0, 0.0);
const vec2 OVERHEAD_AXIS_BLEND = vec2(0.035, 0.16);
const vec2 MIST_LIFETIME_S = vec2(1.85, 3.20);
const vec2 MIST_OPACITY = vec2(0.08, 0.18);
const vec2 MIST_BILLOW_HEIGHT_M = vec2(0.16, 0.55);
const float MIST_DRAG = 1.9;
const float DROPLET_SHUTTER_S = 0.021;
const vec2 DROPLET_TRAIL_M = vec2(0.045, 0.23);
const vec2 DROPLET_DRAG = vec2(0.76, 1.48);

varying flat int lane;
varying flat float seed;
varying flat float life;
varying flat float strength;
varying flat vec3 sheet_right;
varying flat vec3 sheet_up;
varying flat vec3 sheet_front;
varying vec3 positive_light;
varying vec3 negative_light;
varying float surface_clearance;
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
    if (part == MIST) return mix(MIST_LIFETIME_S.x, MIST_LIFETIME_S.y, energy);
    return mix(0.70, 1.45, energy);
}

vec3 flight(vec3 initial, vec3 terminal, float drag, float age) {
    float inertia = (1.0 - exp(-drag * age)) / drag;
    return initial * inertia + terminal * (age - inertia);
}

vec3 column_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age) {
    vec2 plane = vec2(uv.x - 0.5, 0.965 - uv.y);
    vec2 size = mix(SMALL_COLUMN_SIZE_M, LARGE_COLUMN_SIZE_M, strength);
    float tip = max(0.0, plane.y);
    // The bake already contains the fall under gravity. Only the upper sheet rolls back out of the impact plane.
    vec3 roll = outward * (1.55 * strength * smoothstep(0.12, 0.62, life) * tip * tip);
    return frame[0] * plane.x * size.x + frame[1] * plane.y * size.y + roll + wind * (0.035 * age * age * tip);
}

float mist_waterline(vec2 p) {
    float t = clamp((impact_clock - fft_sea_times.x) / max(0.001, fft_sea_times.y - fft_sea_times.x), 0.0, 1.0);
    vec2 shelter_uv = (p - swell_shelter_domain.xy) * swell_shelter_domain.zw;
    float exposure = 1.0;
    if (swell_shelter_domain.z > 0.0 && all(greaterThanEqual(shelter_uv, vec2(0))) && all(lessThanEqual(shelter_uv, vec2(1))))
        exposure = swell_transmission(shelter_uv);
    vec2 swell_uv = fft_tile_uv(p, FFT_DOMAIN_M.x, 0.0);
    vec2 chop_uv = fft_tile_uv(p, FFT_DOMAIN_M.y, FFT_TILE_ROWS);
    vec2 heights = vec2(fft_interpolated_field(swell_uv, t).y * exposure, fft_interpolated_field(chop_uv, t).y);
    vec2 bed_uv = survey_uv(p, textureSize(coastal_bed, 0));
    vec3 orbit = cross_sea_displacement(p) + vec3(0.0, dot(heights, fft_sea_gains), 0.0);
    return special_sea_orbit(p, impact_clock, orbit).y + textureLod(coastal_bed, bed_uv, 0.0).b * offshore_rise_m;
}

vec3 mist_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age, vec3 origin, out float clearance) {
    // The cliff removes the onshore component of the wind at its foot.
    vec3 lee_wind = wind - outward * min(0.0, dot(wind, outward));
    vec3 drift = flight(outward * (0.45 + strength), lee_wind * 0.44, MIST_DRAG, age);
    vec2 extent = vec2(1.25 + 3.75 * life, 0.50 + 1.20 * life) * (0.65 + strength);
    vec3 corner = frame[0] * ((uv.x - 0.5) * extent.x) + frame[1] * ((0.5 - uv.y) * extent.y);
    vec3 coastal = (coast_from_world * vec4(origin + drift, 1.0)).xyz;
    float roll = sin(PI * life) * (0.65 + 0.35 * cos(seed * TAU + life * TAU));
    float lift = mix(MIST_BILLOW_HEIGHT_M.x, MIST_BILLOW_HEIGHT_M.y, roll * strength);
    clearance = lift + corner.y;
    return drift + corner + WORLD_UP * (mist_waterline(coastal.xz) - coastal.y + lift);
}

vec3 droplet_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age) {
    float sample_id = seed + float(lane);
    float size = hash(sample_id * 5.0);
    vec3 tangent = vec3(outward.z, 0.0, -outward.x);
    vec3 scatter = outward * (0.22 + hash(sample_id)) + tangent * (hash(sample_id * 2.0) - 0.5);
    vec3 launch = (0.32 * scatter + WORLD_UP) * mix(2.9, 8.4, strength) * mix(0.77, 1.14, size);
    float drag = mix(DROPLET_DRAG.y, DROPLET_DRAG.x, size);
    vec3 terminal = wind - WORLD_UP * (GRAVITY_MPS2 / drag);
    vec3 travel = flight(launch, terminal, drag, age);
    vec3 velocity = mix(terminal, launch, exp(-drag * age));
    vec2 projected = vec2(dot(velocity, frame[0]), dot(velocity, frame[1]));
    float speed = length(projected);
    vec2 along = speed > 0.001 ? projected / speed : vec2(0, 1);
    float width = mix(0.06, 0.11, size);
    float shutter = clamp(speed * DROPLET_SHUTTER_S, DROPLET_TRAIL_M.x, DROPLET_TRAIL_M.y);
    vec2 plane = along * ((0.5 - uv.y) * (width + shutter)) + vec2(along.y, -along.x) * ((uv.x - 0.5) * width);
    return travel + frame[0] * plane.x + frame[1] * plane.y;
}

vec3 spray_offset(vec2 uv, vec3 origin, vec3 outward, mat3 frame, vec3 wind, float age, out float clearance) {
    if (lane == MIST) return mist_offset(uv, outward, frame, wind, age, origin, clearance);
    vec3 offset;
    if (lane == COLUMN) offset = column_offset(uv, outward, frame, wind, age);
    else if (lane == PILE_RING) {
        float radius = (0.22 + 1.25 * life) * mix(0.8, 1.4, strength);
        vec2 ring = (uv - 0.5) * 2.0 * radius;
        offset = vec3(ring.x, 0.07 + 0.25 * sin(PI * life), ring.y);
    } else offset = droplet_offset(uv, outward, frame, wind, age);
    clearance = offset.y;
    return offset;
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
        sprite_coordinates = lane == COLUMN ? UV : UV2;
        float clearance;
        vec3 offset = spray_offset(sprite_coordinates, origin, outward, frame, local_wind(origin), age, clearance);
        VERTEX = (VIEW_MATRIX * vec4(origin + offset, 1.0)).xyz;
        sheet_right = mat3(VIEW_MATRIX) * frame[0];
        sheet_up = mat3(VIEW_MATRIX) * frame[1];
        sheet_front = mat3(VIEW_MATRIX) * frame[2];
        surface_clearance = clearance;
        POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
    }
}

vec2 sprite_uv(float frame, vec2 uv, float variant) {
    vec2 tile = vec2(mod(frame, FRAMES_PER_ROW), floor(frame / FRAMES_PER_ROW));
    tile += FRAMES_PER_ROW * vec2(mod(variant, 2.0), floor(variant / 2.0));
    return (tile + clamp(uv, vec2(0.5 / TILE_PIXELS), vec2(1.0 - 0.5 / TILE_PIXELS))) / ATLAS_SIDE;
}

vec2 normal_tilt(vec2 atlas_uv) {
    vec2 tile = floor(atlas_uv * ATLAS_SIDE);
    vec2 margin = vec2(0.5 / NORMAL_TILE_PIXELS);
    vec2 local = clamp(atlas_uv * ATLAS_SIDE - tile, margin, 1.0 - margin);
    return (texture(spray_normal, (tile + local) / ATLAS_SIDE).rg * 255.0 - 128.0) / 127.0;
}

vec3 column_normal(vec2 earlier, vec2 later, vec2 weights, float resolved) {
    if (resolved <= 0.0) return vec3(0.0, 0.0, 1.0);
    vec2 tilt = (normal_tilt(earlier) * weights.x + normal_tilt(later) * weights.y) * resolved;
    float front = sqrt(max(0.0001, 1.0 - dot(tilt, tilt)));
    // The height and width of the displayed water sheet stretch the two baked tangents differently.
    vec2 size_m = mix(SMALL_COLUMN_SIZE_M, LARGE_COLUMN_SIZE_M, strength);
    return normalize(vec3(tilt.x, tilt.y * size_m.x / size_m.y, front));
}

float column_density(vec2 uv, out vec3 positive, out vec3 negative, out vec3 surface_normal) {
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
    float footprint = max(length(dFdx(uv)), length(dFdy(uv))) * NORMAL_TILE_PIXELS;
    float resolved = 1.0 - smoothstep(NORMAL_FILTER_TEXELS.x, NORMAL_FILTER_TEXELS.y, footprint);
    surface_normal = column_normal(earlier, later, weights, resolved * smoothstep(0.012, 0.12, density));
    return density;
}

float ring_density(vec2 uv) {
    vec2 p = uv - 0.5;
    float angle = atan(p.y, p.x);
    float curl = sin(5.0 * angle + 17.0 * seed + life * 3.0) + 0.45 * sin(11.0 * angle + 9.0 * seed);
    float band = abs(length(p) - (0.39 + 0.028 * curl));
    return (1.0 - smoothstep(0.007, 0.06, band)) * smoothstep(-1.2, 0.2, curl + 0.58);
}

float mist_density(vec2 uv) {
    vec2 p = 2.0 * uv - 1.0;
    float phase = seed * TAU + life * TAU;
    p.y += 0.16 * sin(3.8 * p.x + phase) + 0.07 * sin(8.4 * p.x - phase);
    float core = 1.0 - smoothstep(0.14, 1.0, dot(p, p));
    vec2 folds = vec2(0.5 + 0.43 * p.x, 0.79 + 0.15 * p.y + 0.07 * sin(phase));
    float frame = 6.0 + 7.0 * life;
    float variant = floor(seed * 4.0);
    float first = texture(spray_density, sprite_uv(floor(frame), folds, variant)).r;
    float next = texture(spray_density, sprite_uv(ceil(frame), folds, variant)).r;
    return core * mix(0.38, 1.0, mix(first, next, fract(frame))) * mix(MIST_OPACITY.x, MIST_OPACITY.y, strength);
}

float droplet_density(vec2 uv) {
    vec2 p = uv - 0.5;
    float bead = length((p - vec2(0.05, -0.18)) * vec2(1.35, 0.95)) - 0.21;
    float fringe = length((p + vec2(0.19, -0.21)) * vec2(1.45, 1.05)) - 0.09;
    float edge = min(bead, fringe);
    float width = clamp(fwidth(edge), 0.035, 0.20);
    return 1.0 - smoothstep(-width, width, edge);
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
    vec3 sheet_normal = vec3(0.0, 0.0, 1.0);
    if (lane == COLUMN) density = column_density(sprite_coordinates, positive_light, negative_light, sheet_normal);
    else if (lane == PILE_RING) density = ring_density(sprite_coordinates);
    else if (lane == MIST) density = mist_density(sprite_coordinates);
    else density = droplet_density(sprite_coordinates);
    float envelope = lane == MIST ? smoothstep(0.035, 0.26, life) : smoothstep(0.0, 0.055, life);
    envelope *= 1.0 - smoothstep(0.69, 1.0, life);
    float soft_water = smoothstep(-0.09, 0.12, surface_clearance);
    ALPHA = density * envelope * spray_activity * soft_water;
#ifndef COASTAL_HALF_PASS
    ALPHA *= sheet_depth_fade(SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX);
#endif
    if (ALPHA < 0.002) discard;
    ALBEDO = mix(vec3(0.69, 0.76, 0.80), vec3(0.90, 0.94, 0.97), density);
    float sky_fill = mix(0.45, 0.95, positive_light.y);
    if (lane == COLUMN) {
        NORMAL = normalize(mat3(sheet_right, sheet_up, sheet_front) * sheet_normal);
        vec3 sky_up = mat3(VIEW_MATRIX) * WORLD_UP;
        sky_fill *= 1.0 + COLUMN_SKY_RELIEF * dot(NORMAL - sheet_front, sky_up);
    }
    EMISSION = ALBEDO * coastal_sky_fill * sky_fill;
}

void light() {
    vec3 direction = vec3(dot(LIGHT, sheet_right), dot(LIGHT, sheet_up), dot(LIGHT, sheet_front));
    vec3 response = mix(negative_light, positive_light, step(vec3(0.0), direction));
    float scatter = dot(direction * direction, response);
    if (lane == COLUMN) {
        float surface_light = max(0.0, dot(NORMAL, LIGHT) + COLUMN_DIFFUSE_WRAP);
        float planar_light = max(0.0, direction.z + COLUMN_DIFFUSE_WRAP);
        scatter *= 1.0 + COLUMN_RELIEF_WEIGHT * (surface_light - planar_light) / (1.0 + COLUMN_DIFFUSE_WRAP);
    }
    float transmission = pow(max(0.0, -dot(VIEW, LIGHT)), 4.0) * (1.0 - 0.55 * ALPHA);
    DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (scatter + 0.32 * transmission) / PI;
}
