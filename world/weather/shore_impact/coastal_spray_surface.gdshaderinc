#include "res://world/weather/fft_sampling.gdshaderinc"
#include "res://world/weather/wave_particles.gdshaderinc"
#include "res://world/weather/shore_impact/rock_waterline.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"
#include "res://world/weather/spray_ray.gdshaderinc"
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
uniform sampler3D spray_billows : repeat_enable, filter_linear;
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
const vec3 SOFT_SPRAY_POSITIVE_LIGHT = vec3(0.65, 0.88, 0.72);
const vec3 SOFT_SPRAY_NEGATIVE_LIGHT = vec3(0.65, 0.44, 0.57);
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
const vec2 CURTAIN_CONTACT_REFINE_M = vec2(0.70, 1.85);
const vec2 CURTAIN_WATER_FADE_M = vec2(0.06, 0.58);
const float SHEET_BOTTOM_FEATHER_UV = 0.045;
const vec2 SPRAY_ATLAS_TILES = vec2(8.0);
const vec2 SURGE_ATLAS_TILES = vec2(16.0, 8.0);
const float FRAMES_PER_ROW = 4.0;
const float FLOW_UV_RANGE = 0.5;
const vec3 WORLD_UP = vec3(0.0, 1.0, 0.0);
const vec2 OVERHEAD_AXIS_BLEND = vec2(0.035, 0.16);
const vec2 COLUMN_UPRIGHT_VIEW = vec2(0.63, 0.94);
const vec2 WHITEWATER_DETAIL_RANGE_M = vec2(23.0, 54.0);
const vec2 WHITEWATER_FILTER_M = vec2(0.13, 0.49);
const float WHITEWATER_FRINGE_UV = 0.112;
const vec2 WHITEWATER_CORNER_TRIM_UV = vec2(0.085, 0.134);
const vec4 CULLED_SPRAY_POSITION = vec4(-2.0, -2.0, 0.0, 1.0);
const float DROPLET_SHUTTER_S = 0.021;
const vec2 DROPLET_TRAIL_M = vec2(0.045, 0.23);
const vec2 DROPLET_DRAG = vec2(0.76, 1.48);

varying flat int lane;
varying flat float seed;
varying flat float life;
varying flat float strength;
varying flat float throw_scale;
varying flat float shore_slide;
varying flat float part_weight;
varying flat int form;
varying flat mat3 sheet_frame;
// The spare channels carry wet-core strength or mist lighting without adding interpolators.
varying vec4 positive_light;
varying vec4 negative_light;
// Mist and water use disjoint payloads, which keeps the shared MultiMesh under Forward+'s varying limit.
varying vec3 spray_uv_or_mist_radii;
varying vec4 spray_contact_or_mist_center;

vec2 spray_uv() { return spray_uv_or_mist_radii.xy; }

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
#include "res://world/weather/shore_impact/coastal_spray_mist.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_spray_detail.gdshaderinc"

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
    float upright = smoothstep(COLUMN_UPRIGHT_VIEW.x, COLUMN_UPRIGHT_VIEW.y, abs(frame[2].y));
    vec3 up = normalize(mix(frame[1], WORLD_UP, upright));
    // Baked gravity controls the profile. The upper edge rolls seaward as the sheet turns over.
    float curl = (1.55 * smoothstep(0.12, 0.62, life) + 1.35 * upright) * strength * tip * tip;
    vec3 roll = outward * curl + seaward_wind(wind, outward) * (0.026 * age * age * tip);
    return frame[0] * plane.x * size.x + up * plane.y * size.y + roll;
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

vec3 spray_offset(vec2 uv, vec3 origin, vec3 outward, mat3 frame, vec3 wind, float age) {
    if (surge_sheet()) return surge_offset(uv, outward, wind, age, origin);
    if (lane == SPRAY_COLUMN) return column_offset(uv, outward, frame, wind, age);
    if (lane == SPRAY_RING) {
        float radius = (0.22 + 1.25 * life) * mix(0.8, 1.4, strength);
        vec2 ring = (uv - 0.5) * 2.0 * radius;
        vec3 offset = vec3(ring.x, 0.0, ring.y);
        offset.y = (use_spray_history ? to_surface(origin + offset) : 0.0) + 0.07 + 0.25 * sin(PI * life);
        return offset;
    }
    return droplet_offset(uv, outward, frame, wind, age);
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

mat3 shore_spray_frame(vec3 outward) {
    vec3 tangent = cross(WORLD_UP, outward);
    if (lane == SURGE_APRON) return mat3(tangent, outward, WORLD_UP);
    return mat3(tangent, WORLD_UP, outward);
}

mat3 spray_pose_frame(vec3 outward, vec3 eye_axis) {
    if (lane == SPRAY_RING) return mat3(1.0);
    if (surge_sheet() || mist_lane()) return shore_spray_frame(outward);
    return spray_frame(eye_axis, outward);
}

struct SheetPose {
    vec2 uv;
    vec3 world;
    vec3 coast;
    float clearance;
};

SheetPose position_sheet(vec3 origin, vec3 outward, mat3 frame, vec3 wind, float age, vec2 water_uv, vec2 round_uv) {
    vec2 uv = surge_sheet() ? (round_uv - 0.5) * SURGE_UV_PADDING + 0.5 : (lane == SPRAY_COLUMN ? water_uv : round_uv);
    vec3 offset = spray_offset(uv, origin, outward, frame, wind, age);
    vec3 point = origin + offset;
    vec3 coast = (coast_from_world * vec4(point, 1.0)).xyz;
    if (surge_sheet()) {
        vec3 corrected = keep_surge_off_rock(coast);
        point += inverse(mat3(coast_from_world)) * (corrected - coast);
        coast = corrected;
    }
    float clearance = offset.y;
    if (use_spray_history && (lane == SURGE_APRON || clearance < FULL_CONTACT_HEIGHT_M))
        clearance = coast.y - spray_water_height(coast.xz);
    return SheetPose(uv, point, coast, clearance);
}

struct SprayInstance {
    SprayStrike record;
    float seed;
    int form;
    float scale;
    float age;
    float life;
};

SprayInstance spray_instance(vec4 custom, int slot) {
    ivec2 pixel = ivec2(floor(custom.xy + float(SPRAY_FIELD_SIDE) * 0.5));
    SprayStrike strike = read_spray_strike(custom, pixel, slot);
    float variation = use_spray_history ? spray_seed(pixel, strike.contact.x) : fract(custom.w + hash(floor(strike.contact.x * 7.0)));
    int shape = surge_form(strike, variation);
    float scale = surge_scale(strike.contact.w);
    float age = impact_clock - strike.contact.x - surge_delay(lane, shape, scale, variation);
    float progress = clamp(age / spray_duration(lane, strike.contact.z, scale, variation), 0.0, 1.0);
    return SprayInstance(strike, variation, shape, scale, age, progress);
}

struct SprayDrawPose {
    vec4 clip;
    vec3 view;
    mat3 frame;
    vec3 uv_or_radii;
    vec4 contact_or_center;
};

SprayDrawPose project_spray(vec3 origin, vec3 outward, float age, vec2 water_uv, vec2 round_uv,
        mat4 view, mat4 inv_view, mat4 projection, mat4 inv_projection) {
    mat3 frame = spray_pose_frame(outward, normalize(inv_view[2].xyz));
    mat3 view_axes = mat3(view) * frame;
    vec3 wind = local_wind(origin);
    if (mist_lane()) {
        MistPose mist = lane == SURGE_VEIL ? surge_mist(origin, outward, wind, age) : impact_mist(origin, outward, wind, age);
        vec3 center = (view * vec4(mist.center, 1.0)).xyz;
        vec3 point;
        vec4 clip = position_mist(round_uv, center, mist.radii, view_axes, projection, inv_projection, point);
        return SprayDrawPose(clip, point, view_axes, mist.radii, vec4(center, mist.center.y - mist.loft));
    }
    SheetPose pose = position_sheet(origin, outward, frame, wind, age, water_uv, round_uv);
    vec3 point = (view * vec4(pose.world, 1.0)).xyz;
    return SprayDrawPose(projection * vec4(point, 1.0), point, view_axes, vec3(pose.uv, 0.0), vec4(pose.coast, pose.clearance));
}

float spray_part_weight(float distance_m, float surge) {
    if (lane >= SURGE_LEAD) return surge * surge_layer_weight(lane, form, throw_scale, seed);
    if (lane == SPRAY_COLUMN) return 1.0 - 0.67 * surge;
    return use_spray_history ? spray_detail_weight(lane, distance_m, strength) : 1.0;
}

void vertex() {
    int packed = int(INSTANCE_CUSTOM.z + 0.5);
    lane = packed % SPRAY_LANES;
    POSITION = CULLED_SPRAY_POSITION;
    SprayInstance strike = spray_instance(INSTANCE_CUSTOM, packed / SPRAY_LANES);
    seed = strike.seed;
    form = strike.form;
    life = strike.life;
    strength = strike.record.contact.z;
    throw_scale = strike.scale;
    shore_slide = strike.record.shore.x;
    vec3 origin = MODEL_MATRIX[3].xyz + MODEL_MATRIX[1].xyz * (strike.record.contact.y + u_TideLevel);
    float distance_m = distance(INV_VIEW_MATRIX[3].xyz, origin);
    part_weight = spray_part_weight(distance_m, surge_coverage(strike.record.contact));
    if (strength > 0.0 && part_weight > 0.0 && strike.age >= 0.0 && life < 1.0 && spray_activity > 0.0) {
        SprayDrawPose pose = project_spray(origin, normalize(MODEL_MATRIX[2].xyz), strike.age, UV, UV2, VIEW_MATRIX,
            INV_VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX);
        sheet_frame = pose.frame;
        spray_uv_or_mist_radii = pose.uv_or_radii;
        spray_contact_or_mist_center = pose.contact_or_center;
        VERTEX = pose.view;
        POSITION = pose.clip;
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
    float height_above_root = lane == SURGE_APRON ? 0.0 : (ATLAS_WATERLINE_V - spray_uv().y) * sheet_size().y;
    float root_gap = spray_contact_or_mist_center.w - height_above_root;
    float exposed = smoothstep(ROOT_EXPOSURE_M.x, ROOT_EXPOSURE_M.y, root_gap);
    float width = mix(ROOT_FEATHER_UV.x, ROOT_FEATHER_UV.y, exposed);
    // Each advected frame carries its own baked waterline.
    return smoothstep(vec2(0.0), vec2(width), ATLAS_WATERLINE_V - frame_v);
}

struct AdvectedSprayFrames {
    vec2 earlier;
    vec2 later;
    vec2 root_v;
    vec2 velocity;
    float blend;
};

AdvectedSprayFrames advected_spray_frames(vec2 uv, float variant, vec2 atlas_tiles, sampler2D flow_map) {
    float frame = life * LAST_FRAME;
    float first = floor(frame), fraction = fract(frame);
    vec2 flow = (texture(flow_map, sprite_uv(first, uv, variant, atlas_tiles)).rg - 0.5) * FLOW_UV_RANGE;
    float next = min(first + 1.0, LAST_FRAME);
    vec2 next_flow = (texture(flow_map, sprite_uv(next, uv, variant, atlas_tiles)).rg - 0.5) * FLOW_UV_RANGE;
    vec2 earlier_uv = uv - fraction * flow;
    vec2 later_uv = uv + (1.0 - fraction) * next_flow;
    return AdvectedSprayFrames(sprite_uv(first, earlier_uv, variant, atlas_tiles),
        sprite_uv(next, later_uv, variant, atlas_tiles), vec2(earlier_uv.y, later_uv.y), mix(flow, next_flow, fraction), fraction);
}

struct SheetSample {
    float density;
    vec3 positive;
    vec3 negative;
    vec3 normal;
    float wet_core;
};

SheetSample column_sample(vec2 uv, float variant, vec2 atlas_tiles, float distance_m, sampler2D density_map,
        sampler2D flow_map, sampler2D normals, sampler2D light_positive, sampler2D light_negative) {
    AdvectedSprayFrames frames = advected_spray_frames(uv, variant, atlas_tiles, flow_map);
    vec2 densities = vec2(texture(density_map, frames.earlier).r, texture(density_map, frames.later).r);
    densities *= atlas_root_feather(frames.root_v);
    vec2 weighted = densities * vec2(1.0 - frames.blend, frames.blend);
    float density = weighted.x + weighted.y;
    vec2 weights = weighted / max(density, 0.001);
    vec3 positive = texture(light_positive, frames.earlier).rgb * weights.x + texture(light_positive, frames.later).rgb * weights.y;
    vec3 negative = texture(light_negative, frames.earlier).rgb * weights.x + texture(light_negative, frames.later).rgb * weights.y;
    float footprint = max(length(dFdx(uv)), length(dFdy(uv))) * NORMAL_TILE_PIXELS;
    float resolved = 1.0 - smoothstep(NORMAL_FILTER_TEXELS.x, NORMAL_FILTER_TEXELS.y, footprint);
    vec3 normal = column_normal(normals, frames.earlier, frames.later, atlas_tiles, weights,
        resolved * smoothstep(0.012, 0.12, density));
    SprayDetail detail = spray_detail(uv, frames.velocity, sheet_size(), density, distance_m);
    normal = normalize(normal + vec3(detail.tilt, 0.0));
    return SheetSample(min(1.0, density * detail.coverage), positive, negative, normal, detail.wet_core);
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

float droplet_density(vec2 uv) {
    vec2 p = uv - 0.5;
    float bead = length((p - vec2(0.05, -0.18)) * vec2(1.35, 0.95)) - 0.21;
    float fringe = length((p + vec2(0.19, -0.21)) * vec2(1.45, 1.05)) - 0.09;
    float edge = min(bead, fringe);
    float width = clamp(fwidth(edge), 0.035, 0.20);
    return 1.0 - smoothstep(-width, width, edge);
}

#ifndef COASTAL_HALF_PASS
vec3 spray_opaque_hit(vec2 screen, mat4 inv_projection) {
    return spray_unproject(screen, textureLod(opaque_depth, screen, 0.0).r, inv_projection);
}

float sheet_depth_fade(vec2 screen, float front_z, mat4 inv_projection) {
    return smoothstep(0.0, 0.26, front_z - spray_opaque_hit(screen, inv_projection).z);
}
#endif

SheetSample folded_surge(vec2 uv, float distance_m) {
    float direction = surge_side() < 0.0 ? -1.0 : 1.0;
    uv.x = 0.5 + (uv.x - 0.5) * direction;
    float phase = seed * TAU + life * 2.8;
    float warp = sin(PI * life) * mix(0.011, 0.035, seed);
    uv += warp * sin(vec2(8.3, 7.2) * uv.yx + vec2(phase, -phase));
    SheetSample sheet = column_sample(uv, surge_variant(), SURGE_ATLAS_TILES, distance_m, surge_density, surge_flow,
        surge_normal, surge_light_positive, surge_light_negative);
    if (direction < 0.0) {
        float right = sheet.positive.x;
        sheet.positive.x = sheet.negative.x;
        sheet.negative.x = right;
        sheet.normal.x = -sheet.normal.x;
    }
    return sheet;
}

float whitewater_fringe(vec2 uv, vec2 billow) {
    float across = 2.0 * abs(uv.x - 0.5);
    vec2 fringe = vec2(uv.y, ATLAS_WATERLINE_V - uv.y) - WHITEWATER_CORNER_TRIM_UV * across * across;
    float edge = min(min(uv.x, 1.0 - uv.x), min(fringe.x, fringe.y));
    float erosion = 0.081 * (1.0 - billow.r) - 0.058 * (billow.g - 0.5);
    return smoothstep(0.0, WHITEWATER_FRINGE_UV, edge - erosion);
}

float whitewater_density(float baked, vec2 uv, vec3 coast, float distance_m) {
    float detail_weight = 1.0 - smoothstep(WHITEWATER_DETAIL_RANGE_M.x, WHITEWATER_DETAIL_RANGE_M.y, distance_m);
    if (detail_weight <= 0.0) return baked;
    float pixel_m = max(length(dFdx(coast)), length(dFdy(coast)));
    float resolved = 1.0 - smoothstep(WHITEWATER_FILTER_M.x, WHITEWATER_FILTER_M.y, pixel_m);
    if (resolved <= 0.0) return baked;
    vec3 flow = coast * vec3(0.28, 0.21, 0.36) + vec3(0.21, 0.43, 0.17) * seed;
    flow.y -= 0.18 * life;
    vec2 billow = texture(spray_billows, flow).rg;
    float folds = smoothstep(0.31, 0.68, billow.r + 0.21 * (billow.g - 0.5));
    float froth = mix(0.28, 1.14, folds) * mix(0.75, 1.12, billow.g) * whitewater_fringe(uv, billow);
    return mix(baked, min(1.0, baked * froth), detail_weight * resolved);
}

SheetSample soft_spray_sample(float density) {
    return SheetSample(density, SOFT_SPRAY_POSITIVE_LIGHT, SOFT_SPRAY_NEGATIVE_LIGHT, vec3(0.0, 0.0, 1.0), 0.0);
}

SheetSample sample_sheet(vec3 view_point) {
    vec2 uv = spray_uv();
    float distance_m = length(view_point);
    if (surge_sheet()) {
        SheetSample sheet = folded_surge(uv, distance_m);
        sheet.density = whitewater_density(sheet.density, uv, spray_contact_or_mist_center.xyz, distance_m);
        return sheet;
    }
    if (lane == SPRAY_COLUMN)
        return column_sample(uv, floor(seed * 4.0), SPRAY_ATLAS_TILES, distance_m, spray_density, spray_flow, spray_normal,
            spray_light_positive, spray_light_negative);
    return soft_spray_sample(lane == SPRAY_RING ? ring_density(uv) : droplet_density(uv));
}

float surge_edge_fade(vec2 uv) {
    float side = min(uv.x, 1.0 - uv.x);
    return smoothstep(0.0, SURGE_EDGE_FADE_UV, min(uv.y, side));
}

float spray_envelope() {
    vec2 rise = vec2(0.0, 0.095);
    float fall = 0.65;
    if (mist_lane()) {
        rise = vec2(0.025, 0.31);
        fall = lane == SURGE_VEIL ? 0.39 : 0.57;
    } else if (surge_sheet()) {
        rise.y = lane == SURGE_APRON ? 0.18 : mix(0.18, 0.21, seed);
        fall = lane == SURGE_APRON ? 0.61 : 0.56;
    }
    float gain = smoothstep(rise.x, rise.y, life) * (1.0 - smoothstep(fall, 1.0, life));
    if (surge_sheet()) gain *= surge_edge_fade(spray_uv());
    if (water_sheet()) gain *= 1.0 - smoothstep(1.0 - SHEET_BOTTOM_FEATHER_UV, 1.0, spray_uv().y);
    return gain * part_weight;
}

vec3 relit_spray_normal(vec3 relief) {
    if (!surge_sheet() || lane == SURGE_APRON) return normalize(sheet_frame * relief);
    // The sparse curtain mesh exposes its triangle edges under steep lighting if we use face normals.
    vec3 front = normalize(sheet_frame * vec3(-wing_slopes(spray_uv()), 1.0));
    vec3 right = normalize(sheet_frame[0] - front * dot(front, sheet_frame[0]));
    return normalize(mat3(right, cross(front, right), front) * relief);
}

float spray_water_contact_alpha() {
    float clearance = spray_contact_or_mist_center.w;
#ifndef COASTAL_HALF_PASS
    if (use_spray_history && (lane == SURGE_LEAD || lane == SURGE_FLANK) && clearance < CURTAIN_CONTACT_REFINE_M.y) {
        // Close to the waves, interpolated vertex heights can leave opaque coverage right at the hardware depth cut.
        vec3 coast = spray_contact_or_mist_center.xyz;
        float sampled_clearance = coast.y - spray_water_height(coast.xz);
        float vertex_weight = smoothstep(CURTAIN_CONTACT_REFINE_M.x, CURTAIN_CONTACT_REFINE_M.y, clearance);
        float refined = mix(min(clearance, sampled_clearance), clearance, vertex_weight);
        return smoothstep(CURTAIN_WATER_FADE_M.x, CURTAIN_WATER_FADE_M.y, refined);
    }
#endif
    return smoothstep(-0.09, surge_sheet() ? 0.36 : 0.12, clearance);
}

float spray_contact_alpha() {
    float water = spray_water_contact_alpha();
    if (!use_spray_history) return water;
    float gap = spray_land_gap(spray_contact_or_mist_center.xyz);
    return water * smoothstep(SHORE_SOFT_CONTACT_M.x, SHORE_SOFT_CONTACT_M.y, gap);
}

float sheet_coverage(vec2 screen, vec3 view_point, mat4 inv_projection, out SheetSample sheet) {
    vec2 uv = spray_uv();
    if (surge_sheet() && (any(lessThan(uv, vec2(0))) || any(greaterThan(uv, vec2(1))))) discard;
    sheet = sample_sheet(view_point);
    float coverage = sheet.density * spray_envelope() * spray_activity;
    if (coverage < MIN_SPRAY_ALPHA) discard;
    coverage *= spray_contact_alpha();
#ifndef COASTAL_HALF_PASS
    coverage *= sheet_depth_fade(screen, view_point.z, inv_projection);
#endif
    return coverage;
}

float mist_coverage(vec2 screen, mat4 inv_projection, mat4 inv_view, mat4 view, mat4 projection,
        out MistTrace trace, out float depth) {
    SprayRay ray = spray_view_ray(screen, inv_projection, inv_view);
#ifdef COASTAL_HALF_PASS
    // The shared half-resolution capture receives scene depth during resolve.
    float opaque_range = MIST_UNOCCLUDED_RANGE_M;
#else
    float opaque_range = dot(spray_opaque_hit(screen, inv_projection) - ray.view_origin, ray.view_direction);
#endif
    trace = integrate_mist(ray, opaque_range, mat3(view));
    float coverage = trace.opacity * spray_envelope() * spray_activity;
    if (coverage < MIN_SPRAY_ALPHA) discard;
    depth = spray_fragment_depth(ray.origin + ray.direction * trace.front_m, view, projection);
    return coverage;
}

void fragment() {
    SheetSample sheet;
    MistLighting mist = MistLighting(0.0, 0.0, 1.0);
    float depth = FRAGCOORD.z;
    if (mist_lane()) {
        MistTrace trace;
        ALPHA = mist_coverage(SCREEN_UV, INV_PROJECTION_MATRIX, INV_VIEW_MATRIX, VIEW_MATRIX, PROJECTION_MATRIX, trace, depth);
        sheet = soft_spray_sample(trace.opacity);
        mist = trace.light;
    } else {
        ALPHA = sheet_coverage(SCREEN_UV, VERTEX, INV_PROJECTION_MATRIX, sheet);
    }
    if (ALPHA < MIN_SPRAY_ALPHA) discard;
    DEPTH = depth;
    positive_light = vec4(sheet.positive, mist_lane() ? mist.direct : sheet.wet_core);
    negative_light = vec4(sheet.negative, mist.weight);
    ALBEDO = mix(vec3(0.69, 0.76, 0.80), vec3(0.90, 0.94, 0.97), sheet.density);
    ALBEDO *= mix(vec3(1.0), WET_CORE_TINT, sheet.wet_core);
    float sky_fill = mix(0.45, 0.95, sheet.positive.y) * mist.sky;
    if (surge_sheet()) sky_fill *= mix(0.94, 1.39, sheet.density);
    if (water_sheet()) {
        NORMAL = relit_spray_normal(sheet.normal);
        vec3 sky_up = mat3(VIEW_MATRIX) * WORLD_UP;
        sky_fill *= 1.0 + COLUMN_SKY_RELIEF * dot(NORMAL - sheet_frame[2], sky_up);
    }
    EMISSION = ALBEDO * coastal_sky_fill * sky_fill;
}

void light() {
    vec3 direction = transpose(sheet_frame) * LIGHT;
    vec3 response = mix(negative_light.xyz, positive_light.xyz, step(vec3(0.0), direction));
    float scatter = dot(direction * direction, response);
    if (water_sheet()) {
        float surface_light = max(0.0, dot(NORMAL, LIGHT) + COLUMN_DIFFUSE_WRAP);
        float planar_light = max(0.0, direction.z + COLUMN_DIFFUSE_WRAP);
        scatter *= 1.0 + COLUMN_RELIEF_WEIGHT * (surface_light - planar_light) / (1.0 + COLUMN_DIFFUSE_WRAP);
    }
    float transmission = pow(max(0.0, -dot(VIEW, LIGHT)), 4.0) * (1.0 - 0.55 * ALPHA);
    float soft_scatter = scatter + 0.32 * transmission;
    if (mist_lane() && negative_light.w > 0.0 && LIGHT_IS_DIRECTIONAL
            && dot(normalize(LIGHT), mat3(VIEW_MATRIX) * spray_mist_light_direction) > MIST_KEY_DIRECTION_MATCH) {
        soft_scatter = mix(soft_scatter, positive_light.w, negative_light.w);
    }
    vec3 shading = vec3(soft_scatter);
    if (water_sheet() && positive_light.w > 0.0)
        shading += wet_spray_light(NORMAL, VIEW, LIGHT, positive_light.w, transmission);
    DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * shading / PI;
}
