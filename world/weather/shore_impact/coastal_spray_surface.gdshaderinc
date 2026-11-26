#include "res://world/weather/fft_sampling.gdshaderinc"
#include "res://world/weather/wave_particles.gdshaderinc"
#include "res://world/weather/shore_impact/rock_waterline.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"
uniform sampler2D spray_density : repeat_disable, filter_linear;
uniform sampler2D spray_flow : repeat_disable, filter_linear;
uniform sampler2D spray_normal : hint_normal, repeat_disable, filter_linear;
uniform sampler2D spray_light_positive : repeat_disable, filter_linear;
uniform sampler2D spray_light_negative : repeat_disable, filter_linear;
uniform sampler2D surge_density : repeat_disable, filter_linear;
uniform sampler2D surge_flow : repeat_disable, filter_linear;
uniform sampler2D surge_normal : hint_normal, repeat_disable, filter_linear;
uniform sampler2D surge_light_positive : repeat_disable, filter_linear;
uniform sampler2D surge_light_negative : repeat_disable, filter_linear;
#ifndef COASTAL_HALF_PASS
#ifdef COASTAL_REPLAY_OPAQUE_DEPTH
uniform sampler2D opaque_depth : repeat_disable, filter_nearest;
#else
uniform sampler2D opaque_depth : hint_depth_texture, repeat_disable, filter_nearest;
#endif
#endif
uniform sampler2D coastal_wind_field : repeat_disable, filter_linear;
uniform sampler2D coastal_spray_history : repeat_disable, filter_nearest;
uniform bool use_spray_history = false;
uniform bool has_coastal_wind = false;
uniform mat4 coast_from_world;
uniform vec2 spray_wind_mps;
uniform vec3 coastal_sky_fill = vec3(0.31, 0.39, 0.43);
uniform float impact_clock;
uniform float spray_activity = 1.0;
uniform float offshore_rise_m = 0.0;
uniform float u_TideLevel = 0.0;
uniform float orbital_steepness = 0.0;

const float GRAVITY_MPS2 = 9.81;
const float LAST_FRAME = 15.0;
const float TILE_PIXELS = 128.0;
const float NORMAL_TILE_PIXELS = 64.0;
const vec2 NORMAL_FILTER_TEXELS = vec2(0.65, 1.65);
const float COLUMN_DIFFUSE_WRAP = 0.58;
const float COLUMN_RELIEF_WEIGHT = 0.64;
const float COLUMN_SKY_RELIEF = 0.28;
const float MIN_SPRAY_ALPHA = 0.002;
const vec2 SMALL_COLUMN_SIZE_M = vec2(1.4, 1.8);
const vec2 LARGE_COLUMN_SIZE_M = vec2(5.0, 7.7);
const vec2 SMALL_WING_SIZE_M = vec2(4.5, 6.8);
const vec2 LARGE_WING_SIZE_M = vec2(18.0, 29.0);
const vec2 SMALL_APRON_SIZE_M = vec2(5.9, 2.9);
const vec2 LARGE_APRON_SIZE_M = vec2(24.0, 9.0);
// The surge bake reserves space for its highest droplets and broad landing wings.
const float SURGE_ATLAS_COVERAGE = 0.80;
const vec2 SURGE_UV_PADDING = vec2(1.39, 1.14);
const float SURGE_EDGE_FADE_UV = 0.035;
const float ATLAS_WATERLINE_V = 0.965;
const vec2 ROOT_FEATHER_UV = vec2(0.032, 0.118);
const vec2 ROOT_EXPOSURE_M = vec2(0.36, 1.85);
const float SHEET_BOTTOM_FEATHER_UV = 0.045;
const vec2 SPRAY_ATLAS_TILES = vec2(8.0);
const vec2 SURGE_ATLAS_TILES = vec2(16.0, 8.0);
const float FRAMES_PER_ROW = 4.0;
const float FLOW_UV_RANGE = 0.5;
const vec3 WORLD_UP = vec3(0.0, 1.0, 0.0);
const vec2 OVERHEAD_AXIS_BLEND = vec2(0.035, 0.16);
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
varying flat float surge;
varying flat float throw_scale;
varying flat float shore_slide;
varying flat float part_weight;
varying flat int form;
varying flat vec3 sheet_right;
varying flat vec3 sheet_up;
varying flat vec3 sheet_front;
varying vec3 positive_light;
varying vec3 negative_light;
varying float surface_clearance;
varying vec2 sprite_coordinates;
varying vec3 spray_coast_position;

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

vec3 flight(vec3 initial, vec3 terminal, float drag, float age) {
    float inertia = (1.0 - exp(-drag * age)) / drag;
    return initial * inertia + terminal * (age - inertia);
}

#include "res://world/weather/shore_impact/coastal_spray_motion.gdshaderinc"

bool surge_sheet() { return lane >= SURGE_LEAD && lane <= SURGE_APRON; }
bool water_sheet() { return lane == SPRAY_COLUMN || surge_sheet(); }

vec2 sheet_size() {
    if (surge_sheet()) return surge_dimensions();
    return mix(SMALL_COLUMN_SIZE_M, LARGE_COLUMN_SIZE_M, strength);
}

vec3 column_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age) {
    vec2 plane = vec2(uv.x - 0.5, ATLAS_WATERLINE_V - uv.y);
    vec2 size = sheet_size();
    float tip = max(0.0, plane.y);
    // The bake already contains the fall under gravity. Only the upper sheet rolls back out of the impact plane.
    vec3 roll = outward * (1.55 * strength * smoothstep(0.12, 0.62, life) * tip * tip);
    return frame[0] * plane.x * size.x + frame[1] * plane.y * size.y + roll + seaward_wind(wind, outward) * (0.026 * age * age * tip);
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
    return drift + corner + WORLD_UP * (spray_water_height(coastal.xz) - coastal.y + lift);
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
    if (lane == SPRAY_MIST) return mist_offset(uv, outward, frame, wind, age, origin, clearance);
    vec3 offset;
    if (lane == SURGE_VEIL) offset = surge_veil(uv, outward, frame, wind, age, origin);
    else if (surge_sheet()) offset = surge_offset(uv, outward, frame, wind, age, origin);
    else if (lane == SPRAY_COLUMN) offset = column_offset(uv, outward, frame, wind, age);
    else if (lane == SPRAY_RING) {
        float radius = (0.22 + 1.25 * life) * mix(0.8, 1.4, strength);
        vec2 ring = (uv - 0.5) * 2.0 * radius;
        offset = vec3(ring.x, 0.0, ring.y);
        offset.y = (use_spray_history ? to_surface(origin + offset) : 0.0) + 0.07 + 0.25 * sin(PI * life);
    } else offset = droplet_offset(uv, outward, frame, wind, age);
    clearance = offset.y;
    return offset;
}

SprayStrike read_spray_strike(vec4 custom, ivec2 pixel, int slot) {
    if (!use_spray_history) return SprayStrike(vec4(custom.x, 0.0, custom.y, 0.0), vec4(0.0));
    vec4 contact = texelFetch(coastal_spray_history, spray_record_pixel(pixel, slot, 0), 0);
    vec4 shore = vec4(0.0);
    if (lane >= SURGE_LEAD && surge_coverage(contact) > 0.0)
        shore = texelFetch(coastal_spray_history, spray_record_pixel(pixel, slot, 1), 0);
    return SprayStrike(contact, shore);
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

struct SprayPose {
    mat3 frame;
    vec2 uv;
    vec3 world;
    vec3 coast;
    float clearance;
};

SprayPose position_spray(vec3 origin, vec3 outward, vec3 eye_axis, float age, vec2 water_uv, vec2 round_uv) {
    mat3 frame = lane == SPRAY_RING ? mat3(1.0) : spray_frame(normalize(eye_axis), outward);
    vec2 uv = surge_sheet() ? (round_uv - 0.5) * SURGE_UV_PADDING + 0.5 : (lane == SPRAY_COLUMN ? water_uv : round_uv);
    float clearance;
    vec3 point = origin + spray_offset(uv, origin, outward, frame, local_wind(origin), age, clearance);
    vec3 coast = (coast_from_world * vec4(point, 1.0)).xyz;
    if (surge_sheet()) {
        vec3 corrected = keep_surge_off_rock(coast);
        point += inverse(mat3(coast_from_world)) * (corrected - coast);
        coast = corrected;
    }
    if (use_spray_history && (lane == SURGE_APRON || lane == SURGE_VEIL || clearance < FULL_CONTACT_HEIGHT_M))
        clearance = coast.y - spray_water_height(coast.xz);
    return SprayPose(frame, uv, point, coast, clearance);
}

void vertex() {
    int packed = int(INSTANCE_CUSTOM.z + 0.5);
    lane = packed % SPRAY_LANES;
    POSITION = vec4(-2.0, -2.0, 0.0, 1.0);
    ivec2 pixel = ivec2(floor(INSTANCE_CUSTOM.xy + float(SPRAY_FIELD_SIDE) * 0.5));
    SprayStrike strike = read_spray_strike(INSTANCE_CUSTOM, pixel, packed / SPRAY_LANES);
    seed = use_spray_history ? spray_seed(pixel, strike.contact.x) : fract(INSTANCE_CUSTOM.w + hash(floor(strike.contact.x * 7.0)));
    form = surge_form(strike, seed);
    strength = strike.contact.z;
    surge = surge_coverage(strike.contact);
    throw_scale = surge_scale(strike.contact.w);
    shore_slide = strike.shore.x;
    float age = impact_clock - strike.contact.x - surge_delay(lane, form, throw_scale, seed);
    life = clamp(age / spray_duration(lane, strength, throw_scale, seed), 0.0, 1.0);
    vec3 origin = MODEL_MATRIX[3].xyz + MODEL_MATRIX[1].xyz * (strike.contact.y + u_TideLevel);
    float distance_m = distance(INV_VIEW_MATRIX[3].xyz, origin);
    part_weight = lane >= SURGE_LEAD ? surge * surge_layer_weight(lane, form, throw_scale, seed)
        : (use_spray_history ? spray_detail_weight(lane, distance_m, strength) : 1.0);
    if (strength > 0.0 && part_weight > 0.0 && age >= 0.0 && life < 1.0 && spray_activity > 0.0) {
        SprayPose pose = position_spray(origin, normalize(MODEL_MATRIX[2].xyz), INV_VIEW_MATRIX[2].xyz, age, UV, UV2);
        VERTEX = (VIEW_MATRIX * vec4(pose.world, 1.0)).xyz;
        sheet_right = mat3(VIEW_MATRIX) * pose.frame[0];
        sheet_up = mat3(VIEW_MATRIX) * pose.frame[1];
        sheet_front = mat3(VIEW_MATRIX) * pose.frame[2];
        sprite_coordinates = pose.uv;
        surface_clearance = pose.clearance;
        spray_coast_position = pose.coast;
        POSITION = PROJECTION_MATRIX * vec4(VERTEX, 1.0);
    }
}

vec2 sprite_uv(float frame, vec2 uv, float variant, vec2 atlas_tiles) {
    vec2 tile = vec2(mod(frame, FRAMES_PER_ROW), floor(frame / FRAMES_PER_ROW));
    float variants_per_row = atlas_tiles.x / FRAMES_PER_ROW;
    tile += FRAMES_PER_ROW * vec2(mod(variant, variants_per_row), floor(variant / variants_per_row));
    return (tile + clamp(uv, vec2(0.5 / TILE_PIXELS), vec2(1.0 - 0.5 / TILE_PIXELS))) / atlas_tiles;
}

vec2 normal_tilt(sampler2D normals, vec2 atlas_uv, vec2 atlas_tiles) {
    vec2 tile = floor(atlas_uv * atlas_tiles);
    vec2 margin = vec2(0.5 / NORMAL_TILE_PIXELS);
    vec2 local = clamp(atlas_uv * atlas_tiles - tile, margin, 1.0 - margin);
    return (texture(normals, (tile + local) / atlas_tiles).rg * 255.0 - 128.0) / 127.0;
}

vec3 column_normal(sampler2D normals, vec2 earlier, vec2 later, vec2 atlas_tiles, vec2 weights, float resolved) {
    if (resolved <= 0.0) return vec3(0.0, 0.0, 1.0);
    vec2 tilt = (normal_tilt(normals, earlier, atlas_tiles) * weights.x + normal_tilt(normals, later, atlas_tiles) * weights.y) * resolved;
    float front = sqrt(max(0.0001, 1.0 - dot(tilt, tilt)));
    // The height and width of the displayed water sheet stretch the two baked tangents differently.
    vec2 size_m = sheet_size();
    return normalize(vec3(tilt.x, tilt.y * size_m.x / size_m.y, front));
}

vec2 atlas_root_feather(vec2 frame_v) {
    float height_above_root = lane == SURGE_APRON ? 0.0 : (ATLAS_WATERLINE_V - sprite_coordinates.y) * sheet_size().y;
    float root_gap = surface_clearance - height_above_root;
    float exposed = smoothstep(ROOT_EXPOSURE_M.x, ROOT_EXPOSURE_M.y, root_gap);
    float width = mix(ROOT_FEATHER_UV.x, ROOT_FEATHER_UV.y, exposed);
    // Each advected frame carries its own baked waterline.
    return smoothstep(vec2(0.0), vec2(width), ATLAS_WATERLINE_V - frame_v);
}

float column_density(vec2 uv, float variant, vec2 atlas_tiles, sampler2D density_map, sampler2D flow_map,
        sampler2D normals, sampler2D light_positive, sampler2D light_negative,
        out vec3 positive, out vec3 negative, out vec3 surface_normal) {
    float frame = life * LAST_FRAME;
    float first = floor(frame), fraction = fract(frame);
    vec2 flow = (texture(flow_map, sprite_uv(first, uv, variant, atlas_tiles)).rg - 0.5) * FLOW_UV_RANGE;
    float next = min(first + 1.0, LAST_FRAME);
    vec2 next_flow = (texture(flow_map, sprite_uv(next, uv, variant, atlas_tiles)).rg - 0.5) * FLOW_UV_RANGE;
    vec2 earlier_uv = uv - fraction * flow;
    vec2 later_uv = uv + (1.0 - fraction) * next_flow;
    vec2 earlier = sprite_uv(first, earlier_uv, variant, atlas_tiles);
    vec2 later = sprite_uv(next, later_uv, variant, atlas_tiles);
    vec2 densities = vec2(texture(density_map, earlier).r, texture(density_map, later).r);
    densities *= atlas_root_feather(vec2(earlier_uv.y, later_uv.y));
    vec2 weighted = densities * vec2(1.0 - fraction, fraction);
    float density = weighted.x + weighted.y;
    vec2 weights = weighted / max(density, 0.001);
    positive = texture(light_positive, earlier).rgb * weights.x + texture(light_positive, later).rgb * weights.y;
    negative = texture(light_negative, earlier).rgb * weights.x + texture(light_negative, later).rgb * weights.y;
    float footprint = max(length(dFdx(uv)), length(dFdy(uv))) * NORMAL_TILE_PIXELS;
    float resolved = 1.0 - smoothstep(NORMAL_FILTER_TEXELS.x, NORMAL_FILTER_TEXELS.y, footprint);
    surface_normal = column_normal(normals, earlier, later, atlas_tiles, weights, resolved * smoothstep(0.012, 0.12, density));
    return density;
}

float surge_variant() {
    if (lane == SURGE_APRON) return seed > (form == SURGE_SPILL ? 0.32 : 0.64) ? 7.0 : 6.0;
    if (lane == SURGE_FLANK) return form == SURGE_REEF && seed < 0.62 ? 5.0 : (seed > 0.77 ? 4.0 : 3.0);
    if (form == SURGE_SPILL) return seed > 0.42 ? 7.0 : 6.0;
    if (form == SURGE_SLANT) return seed < 0.74 ? 4.0 : 1.0;
    if (form == SURGE_REEF) return seed < 0.80 ? 5.0 : 4.0;
    if (form == SURGE_FAN) return seed < 0.76 ? 2.0 : 4.0;
    return step(0.54, seed);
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
    float first = texture(spray_density, sprite_uv(floor(frame), folds, variant, SPRAY_ATLAS_TILES)).r;
    float next = texture(spray_density, sprite_uv(ceil(frame), folds, variant, SPRAY_ATLAS_TILES)).r;
    return core * mix(0.38, 1.0, mix(first, next, fract(frame))) * mix(MIST_OPACITY.x, MIST_OPACITY.y, strength);
}

float veil_density(vec2 uv) {
    vec2 p = 2.0 * uv - 1.0;
    float phase = seed * TAU + life * TAU;
    p.y += 0.23 * sin(2.4 * p.x + phase) + 0.10 * sin(7.1 * p.x - 1.30 * phase);
    float main = 1.0 - smoothstep(0.06, 0.95, dot(p, p));
    float curls = 0.72 + 0.20 * sin(dot(p, vec2(8.6, 5.1)) + phase) + 0.08 * sin(dot(p, vec2(-11.3, 14.1)) - phase);
    return main * curls * mix(0.37, 0.62, throw_scale);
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

float folded_surge(vec2 uv, out vec3 positive, out vec3 negative, out vec3 sheet_normal) {
    float direction = surge_side() < 0.0 ? -1.0 : 1.0;
    uv.x = 0.5 + (uv.x - 0.5) * direction;
    float phase = seed * TAU + life * 2.8;
    float warp = sin(PI * life) * mix(0.011, 0.035, seed);
    uv += warp * sin(vec2(8.3, 7.2) * uv.yx + vec2(phase, -phase));
    float density = column_density(uv, surge_variant(), SURGE_ATLAS_TILES, surge_density, surge_flow,
        surge_normal, surge_light_positive, surge_light_negative, positive, negative, sheet_normal);
    if (direction < 0.0) {
        float right = positive.x;
        positive.x = negative.x;
        negative.x = right;
        sheet_normal.x = -sheet_normal.x;
    }
    return density;
}

float sample_spray(out vec3 positive, out vec3 negative, out vec3 sheet_normal) {
    positive = vec3(0.65, 0.88, 0.72);
    negative = vec3(0.65, 0.44, 0.57);
    sheet_normal = vec3(0.0, 0.0, 1.0);
    if (surge_sheet()) return folded_surge(sprite_coordinates, positive, negative, sheet_normal);
    if (lane == SURGE_VEIL) return veil_density(sprite_coordinates);
    if (lane == SPRAY_COLUMN)
        return column_density(sprite_coordinates, floor(seed * 4.0), SPRAY_ATLAS_TILES, spray_density, spray_flow, spray_normal,
            spray_light_positive, spray_light_negative, positive, negative, sheet_normal);
    if (lane == SPRAY_RING) return ring_density(sprite_coordinates);
    if (lane == SPRAY_MIST) return mist_density(sprite_coordinates);
    return droplet_density(sprite_coordinates);
}

float surge_edge_fade(vec2 uv) {
    float side = min(uv.x, 1.0 - uv.x);
    return smoothstep(0.0, SURGE_EDGE_FADE_UV, min(uv.y, side));
}

float spray_envelope() {
    vec2 rise = vec2(0.0, 0.095);
    float fall = 0.65;
    if (lane == SPRAY_MIST || lane == SURGE_VEIL) {
        rise = vec2(0.025, 0.31);
        fall = lane == SURGE_VEIL ? 0.39 : 0.57;
    } else if (surge_sheet()) {
        rise.y = lane == SURGE_APRON ? 0.18 : mix(0.18, 0.21, seed);
        fall = lane == SURGE_APRON ? 0.61 : 0.56;
    }
    float gain = smoothstep(rise.x, rise.y, life) * (1.0 - smoothstep(fall, 1.0, life));
    if (surge_sheet()) gain *= surge_edge_fade(sprite_coordinates);
    if (water_sheet()) gain *= 1.0 - smoothstep(1.0 - SHEET_BOTTOM_FEATHER_UV, 1.0, sprite_coordinates.y);
    if (lane == SPRAY_COLUMN) gain *= 1.0 - 0.67 * surge;
    return gain * part_weight;
}

vec3 relit_spray_normal(vec3 relief, vec3 view_point) {
    if (!surge_sheet()) return normalize(mat3(sheet_right, sheet_up, sheet_front) * relief);
    vec3 crossed = cross(dFdx(view_point), dFdy(view_point));
    vec3 curved = crossed / max(length(crossed), 0.00001);
    curved *= dot(curved, sheet_front) >= 0.0 ? 1.0 : -1.0;
    vec3 front = normalize(mix(sheet_front, curved, 0.68));
    vec3 right = normalize(sheet_right - front * dot(front, sheet_right));
    return normalize(mat3(right, cross(front, right), front) * relief);
}

float spray_contact_alpha() {
    float water = smoothstep(-0.09, surge_sheet() ? 0.36 : 0.12, surface_clearance);
    if (!use_spray_history) return water;
    float gap = spray_land_gap(spray_coast_position);
    return water * smoothstep(SHORE_SOFT_CONTACT_M.x, SHORE_SOFT_CONTACT_M.y, gap);
}

void fragment() {
    if (surge_sheet() && (any(lessThan(sprite_coordinates, vec2(0))) || any(greaterThan(sprite_coordinates, vec2(1))))) discard;
    vec3 positive, negative, sheet_normal;
    float density = sample_spray(positive, negative, sheet_normal);
    positive_light = positive;
    negative_light = negative;
    float coverage = density * spray_envelope() * spray_activity;
    if (coverage < MIN_SPRAY_ALPHA) discard;
    ALPHA = coverage * spray_contact_alpha();
#ifndef COASTAL_HALF_PASS
    ALPHA *= sheet_depth_fade(SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX);
#endif
    if (ALPHA < MIN_SPRAY_ALPHA) discard;
    ALBEDO = mix(vec3(0.69, 0.76, 0.80), vec3(0.90, 0.94, 0.97), density);
    float sky_fill = mix(0.45, 0.95, positive_light.y);
    if (surge_sheet()) sky_fill *= mix(0.94, 1.39, density);
    if (water_sheet()) {
        NORMAL = relit_spray_normal(sheet_normal, VERTEX);
        vec3 sky_up = mat3(VIEW_MATRIX) * WORLD_UP;
        sky_fill *= 1.0 + COLUMN_SKY_RELIEF * dot(NORMAL - sheet_front, sky_up);
    }
    EMISSION = ALBEDO * coastal_sky_fill * sky_fill;
}

void light() {
    vec3 direction = vec3(dot(LIGHT, sheet_right), dot(LIGHT, sheet_up), dot(LIGHT, sheet_front));
    vec3 response = mix(negative_light, positive_light, step(vec3(0.0), direction));
    float scatter = dot(direction * direction, response);
    if (water_sheet()) {
        float surface_light = max(0.0, dot(NORMAL, LIGHT) + COLUMN_DIFFUSE_WRAP);
        float planar_light = max(0.0, direction.z + COLUMN_DIFFUSE_WRAP);
        scatter *= 1.0 + COLUMN_RELIEF_WEIGHT * (surface_light - planar_light) / (1.0 + COLUMN_DIFFUSE_WRAP);
    }
    float transmission = pow(max(0.0, -dot(VIEW, LIGHT)), 4.0) * (1.0 - 0.55 * ALPHA);
    DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * (scatter + 0.32 * transmission) / PI;
}
