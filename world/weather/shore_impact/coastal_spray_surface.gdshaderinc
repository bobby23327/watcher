#define MODEL_PAINT_OPTICAL
#include "res://world/weather/shore_impact/coastal_spray_contact.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_surge_fall.gdshaderinc"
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
uniform sampler2DArray crest_lace_variants : source_color, repeat_disable, filter_linear_mipmap;
instance uniform int spray_parts = 0;
const int SPRAY_SHEETS_ONLY = 1, SPRAY_MIST_ONLY = 2;
#ifdef COASTAL_REPLAY_OPAQUE_DEPTH
uniform sampler2D opaque_depth : repeat_disable, filter_nearest;
#else
uniform sampler2D opaque_depth : hint_depth_texture, repeat_disable, filter_nearest;
#endif
uniform sampler2D coastal_wind_field : repeat_disable, filter_linear;
uniform sampler2D coastal_spray_history : repeat_disable, filter_nearest;
uniform bool use_spray_history = false;
uniform bool has_coastal_wind = false;
uniform mat4 coast_from_world;
uniform vec2 spray_wind_mps;
uniform vec3 coastal_sky_fill = vec3(0.31, 0.39, 0.43);
uniform float spray_activity = 1.0;

const float GRAVITY_MPS2 = 9.81;
const float TILE_PIXELS = 192.0;
const float NORMAL_TILE_PIXELS = 96.0;
const vec2 NORMAL_FILTER_TEXELS = vec2(0.65, 1.65);
const float COLUMN_DIFFUSE_WRAP = 0.58;
const float COLUMN_RELIEF_WEIGHT = 0.64;
const float COLUMN_SKY_RELIEF = 0.28;
const float MIN_SPRAY_ALPHA = 0.002;
const float THIN_SHEET_CONTACT_M = 0.26;
const float BAKED_DEPTH_M = 2.4;
const float SURGE_BAKE_WIDTH_M = 5.8;
const float FLIP_BAKE_WIDTH_M = 5.3;
const float TALL_PLUME_DEPTH_RATIO = 0.24;
const vec2 SPRAY_RELEASE_PHASE = vec2(0.43, 0.79);
const float AEROSOL_FRAME_LOD = 3.0;
const float CURTAIN_ROOT_CLEARANCE_M = 0.22;
const vec3 SOFT_SPRAY_POSITIVE_LIGHT = vec3(0.65, 0.88, 0.72);
const vec3 SOFT_SPRAY_NEGATIVE_LIGHT = vec3(0.54, 0.34, 0.46);
const vec2 SMALL_COLUMN_SIZE_M = vec2(0.89, 0.65);
const vec2 LARGE_COLUMN_SIZE_M = vec2(3.65, 3.85);
// The surge bake reserves space for its highest droplets and broad landing wings.
const float SURGE_ATLAS_COVERAGE = 0.80;
const float SURGE_EDGE_FADE_UV = 0.035;
const float ATLAS_WATERLINE_V = 0.965;
const vec2 ROOT_FEATHER_UV = vec2(0.032, 0.118);
const vec2 ROOT_EXPOSURE_M = vec2(0.36, 1.85);
const vec2 DRAINING_ROOT_HEIGHT_M = vec2(1.05, 2.80);
const vec2 CURTAIN_CONTACT_REFINE_M = vec2(0.70, 1.85);
const vec2 CURTAIN_WATER_FADE_M = vec2(0.06, 0.58);
const float SHEET_BOTTOM_FEATHER_UV = 0.045;
const vec2 STRIKE_FRAME_GRID = vec2(8.0, 6.0);
const vec2 SPRAY_ATLAS_TILES = STRIKE_FRAME_GRID * vec2(2.0, 2.0);
const vec2 SURGE_ATLAS_TILES = STRIKE_FRAME_GRID * vec2(4.0, 2.0);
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
varying flat vec2 shore_alignment;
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
#include "res://world/weather/shore_impact/coastal_spray_profile.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_spray_facing.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_spray_mist.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_spray_detail.gdshaderinc"
float returning_spray_fraction(float v) {
    float phase = smoothstep(SPRAY_RELEASE_PHASE.x, SPRAY_RELEASE_PHASE.y, life);
    // When the feed stops, the flat foot of the liquid sheet breaks up before the heavier tips.
    float foot = smoothstep(0.53, 0.90, v);
    phase = mix(phase, 1.0 - (1.0 - phase) * (1.0 - phase) * (1.0 - phase), foot);
    return use_spray_history ? phase * smoothstep(0.45, 0.91, strength) : 0.0;
}

// Project overlapping pockets of airborne spray. Coordinates travel with the sheet so a frozen plume
// keeps its silhouette as the observer moves. The outer shoulders lose optical depth on every side.
float returning_mist_cover(vec2 uv, vec2 billow) {
    vec2 p = uv + (billow - 0.5) * vec2(0.15, 0.13);
    float side = fract(seed * 13.71) - 0.5;
    vec2 core = (p - vec2(0.50 + 0.12 * side, 0.45)) / vec2(0.36, 0.42);
    vec2 left = (p - vec2(0.29, 0.54 - 0.24 * side)) / vec2(0.24, 0.28);
    vec2 right = (p - vec2(0.72, 0.53 + 0.26 * side)) / vec2(0.25, 0.32);
    vec3 radius2 = vec3(dot(core, core), dot(left, left), dot(right, right));
    vec3 air = smoothstep(vec3(0.28), vec3(1.16), radius2);
    float feather = 1.0 - air.x * air.y * air.z;
    vec2 margin = min(uv, 1.0 - uv);
    feather *= smoothstep(0.0, 0.075, min(margin.x, margin.y));
    return feather * mix(0.48, 1.0, smoothstep(0.21, 0.72, billow.x + 0.18 * (billow.y - 0.5)));
}

vec2 returning_mist_billows(vec2 uv) {
    vec3 parcel = vec3(uv * vec2(0.84, 0.71), seed) + seed * vec3(1.23, 0.37, 1.82);
    return texture(spray_billows, parcel + life * vec3(0.08, -0.10, 0.14)).rg;
}

float dispersed_mip(vec2 texel, float minimum) {
    vec2 dx = dFdx(texel), dy = dFdy(texel);
    return max(minimum, 0.5 * log2(max(1.0, max(dot(dx, dx), dot(dy, dy)))));
}

#include "res://world/weather/shore_impact/coastal_tall_spray.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_cliff_spume.gdshaderinc"

bool surge_sheet() { return lane == SURGE_LEAD || lane == SURGE_FLANK; }
bool water_sheet() { return lane == SPRAY_COLUMN || surge_sheet() || lane == SURGE_FOAM_CARD; }

vec2 sheet_size() {
    if (is_cliff_spume()) return vec2(cliff_spume_size());
    if (is_tall_spray()) return tall_sheet_size();
    if (lane >= SURGE_LEAD) return surge_dimensions();
    float narrow = smoothstep(0.20, 0.79, seed + 0.16 * abs(shore_alignment.x));
    vec2 aspect = mix(vec2(1.26, 0.66), vec2(0.74, 1.25), narrow);
    return mix(SMALL_COLUMN_SIZE_M, LARGE_COLUMN_SIZE_M, strength) * aspect * shore_alignment.y;
}

vec3 column_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age) {
    if (is_cliff_spume()) return cliff_spume_offset(uv, outward, frame, wind, age);
    if (is_tall_spray()) return tall_jet_offset(uv, outward, frame, wind, age);
    vec2 plane = vec2(uv.x - 0.5, ATLAS_WATERLINE_V - uv.y);
    vec2 size = sheet_size();
    float tip = max(0.0, plane.y);
    float overhead = smoothstep(COLUMN_UPRIGHT_VIEW.x, COLUMN_UPRIGHT_VIEW.y, abs(frame[2].y));
    float pivot = column_pivot_height(size.y);
    // Baked gravity controls the profile. The upper edge rolls seaward as the sheet turns over.
    float curl = (1.55 * smoothstep(0.12, 0.62, life) + 1.35 * overhead) * strength * tip * tip;
    vec3 roll = outward * curl + seaward_wind(wind, outward) * (0.026 * age * age * tip);
    // A low sheet opens at its crown as it runs sideways; its source stays pinned to the wet rock.
    float opening = tip * smoothstep(0.04, 0.64, life) * (1.0 - strength);
    roll += cross(WORLD_UP, outward) * (shore_alignment.x * 0.22 * opening * size.x);
    vec3 right = conformal_sheet_right(frame, outward, uv, ATLAS_WATERLINE_V, 0.62);
    float dome = 0.24 * min(size.x, size.y) * sheet_dome_arch(uv, ATLAS_WATERLINE_V);
    return WORLD_UP * pivot + right * (plane.x * size.x * (1.0 + 0.24 * opening))
        + frame[1] * ((plane.y * size.y - pivot) * projected_sheet_height(frame))
        + frame[2] * dome + roll;
}

vec3 droplet_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age) {
    float sample_id = seed + float(lane);
    float size = hash(sample_id * 5.0);
    vec3 tangent = vec3(outward.z, 0.0, -outward.x);
    vec3 scatter = outward * (0.22 + hash(sample_id)) + tangent * (hash(sample_id * 2.0) - 0.5);
    vec3 launch = (0.32 * scatter + WORLD_UP) * mix(1.65, 7.5, strength) * mix(0.77, 1.14, size);
    float drag = mix(DROPLET_DRAG.y, DROPLET_DRAG.x, size);
    vec3 terminal = wind - WORLD_UP * (GRAVITY_MPS2 / drag);
    vec3 travel = flight(launch, terminal, drag, age);
    vec3 velocity = mix(terminal, launch, exp(-drag * age));
    vec2 projected = vec2(dot(velocity, frame[0]), dot(velocity, frame[1]));
    float speed = length(projected);
    vec2 along = speed > 0.001 ? projected / speed : vec2(0, 1);
    float width = mix(0.018, 0.066, strength) * mix(0.68, 1.13, size);
    float shutter = clamp(speed * DROPLET_SHUTTER_S, DROPLET_TRAIL_M.x, DROPLET_TRAIL_M.y);
    vec2 plane = along * ((0.5 - uv.y) * (width + shutter)) + vec2(along.y, -along.x) * ((uv.x - 0.5) * width);
    return travel + frame[0] * plane.x + frame[1] * plane.y;
}

vec3 spray_offset(vec2 uv, vec3 origin, vec3 outward, mat3 frame, vec3 wind, float age) {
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
    return mat3(tangent, WORLD_UP, outward);
}

struct SheetPose {
    vec2 uv;
    vec3 world;
    vec3 coast;
    float clearance;
    float root_stretch;
};

SheetPose position_sheet(vec3 origin, vec3 outward, inout mat3 frame, vec3 wind, float age, vec2 uv, mat4 inv_view, mat4 projection) {
    vec3 offset;
    if (surge_sheet()) offset = view_curtain_offset(uv, origin, outward, wind, age, inv_view, projection, frame);
    else offset = spray_offset(uv, origin, outward, frame, wind, age);
    if (use_spray_history && (surge_sheet() || is_tall_spray() || is_cliff_spume())) {
        // The connected water runs along the cliff. Turning a wide card toward the eye must not bury its inland wing.
        float toe = smoothstep(0.34, 0.92, uv.y);
        offset += outward * (toe * max(0.0, CURTAIN_ROOT_CLEARANCE_M - dot(offset, outward)));
    }
    vec3 point = origin + offset;
    vec3 coast = (coast_from_world * vec4(point, 1.0)).xyz;
    if (surge_sheet()) {
        vec3 corrected = keep_surge_off_rock(coast);
        point += inverse(mat3(coast_from_world)) * (corrected - coast);
        coast = corrected;
    }
    float clearance = offset.y;
    float root_stretch = 0.0;
    float waterline_v = is_tall_spray() ? TALL_WATERLINE_V : (is_cliff_spume() ? SPUME_ROOT_V : ATLAS_WATERLINE_V);
    float base_weight = (lane == SPRAY_COLUMN || surge_sheet()) ? smoothstep(waterline_v - 0.44, waterline_v, uv.y) : 0.0;
    if (use_spray_history && (clearance < FULL_CONTACT_HEIGHT_M || base_weight > 0.0)) {
        float water = spray_water_height_fast(coast.xz);
        if (base_weight > 0.0) {
            float root_y = (coast_from_world * vec4(origin, 1.0)).y;
            float wave_delta = water - root_y;
            float shift = 0.0;
            if (wave_delta > 0.0) {
                // Lift the connected base onto rising or sloping live crests while late airborne spray keeps its arc.
                float attach = 1.0 - smoothstep(0.42, 0.85, life);
                shift = base_weight * attach * min(wave_delta, 1.65);
            } else if (lane == SPRAY_COLUMN) {
                // Bound downward trough drape so receding waves thin smoothly instead of stretching UV stripes.
                float foot = smoothstep(waterline_v - 0.34, waterline_v, uv.y);
                float max_drape = (is_tall_spray() || is_cliff_spume()) ? 0.55 : 0.78;
                shift = -foot * min(-wave_delta, max_drape);
                root_stretch = foot * max(0.0, -wave_delta);
            }
            if (shift != 0.0) {
                point += inverse(mat3(coast_from_world)) * vec3(0.0, shift, 0.0);
                coast.y += shift;
            }
        }
        clearance = coast.y - water;
    }
    return SheetPose(uv, point, coast, clearance, root_stretch);
}

struct SprayInstance {
    SprayStrike record;
    float seed;
    int form;
    float scale;
    float age;
    float life;
    vec2 aligned_outward;
    vec4 landing;
};

vec2 read_spray_alignment(ivec2 pixel, int slot, vec4 contact) {
    ivec2 aligned = spray_alignment_pixel(pixel, slot);
    if (use_spray_history && lane >= SURGE_LEAD && crest_energy(contact) > 0.0 && aligned.y < textureSize(coastal_spray_history, 0).y)
        return texelFetch(coastal_spray_history, aligned, 0).xy;
    return vec2(0.0);
}

SprayInstance spray_instance(vec4 custom, int slot, int card, int panel) {
    ivec2 pixel = ivec2(floor(custom.xy + float(SPRAY_FIELD_SIDE) * 0.5));
    vec4 contact = use_spray_history
        ? texelFetch(coastal_spray_history, spray_record_pixel(pixel, slot, 0), 0)
        : vec4(custom.x, 0.0, custom.y, 0.0);
    if (use_spray_history && (contact.z <= 0.0 || (lane != SURGE_VEIL && impact_clock < contact.x)))
        return SprayInstance(SprayStrike(contact, vec4(0.0)), 0.0, 0, 1.0, -1.0, 1.0, vec2(0.0), vec4(0.0));
    vec4 shore = vec4(0.0);
    if (use_spray_history && (lane == SPRAY_COLUMN || (lane >= SURGE_LEAD && surge_coverage(contact) > 0.0)))
        shore = texelFetch(coastal_spray_history, spray_record_pixel(pixel, slot, 1), 0);
    SprayStrike strike = SprayStrike(contact, shore);
    float variation = use_spray_history ? spray_seed(pixel, strike.contact.x) : fract(custom.w + spray_seed(ivec2(0), strike.contact.x));
    if (panel == CLIFF_SPUME_PANEL) {
        float elapsed = impact_clock - strike.contact.x - cliff_spume_delay(variation);
        float phase = clamp(elapsed / cliff_spume_duration(strike.contact, variation), 0.0, 1.0);
        return SprayInstance(strike, variation, cliff_spume_form(variation, strike.shore), cliff_spume_site_scale(strike.shore),
                elapsed, phase, vec2(0.0), vec4(0.0));
    }
    if (panel == TALL_SPRAY_PANEL) {
        variation = tall_spray_seed(variation);
        int tall_form = TALL_SPRAY_FORM_BASE + int(variation * float(TALL_SPRAY_FORMS));
        float elapsed = impact_clock - strike.contact.x - tall_spray_delay(variation);
        float phase = clamp(elapsed / tall_spray_duration(strike.contact, variation), 0.0, 1.0);
        return SprayInstance(strike, variation, tall_form, surge_scale(strike.contact.w), elapsed, phase, vec2(0), vec4(0));
    }
    if (panel > 0) variation = fringe_seed(panel, variation);
    int shape = surge_form(strike, variation);
    float scale = surge_scale(strike.contact.w);
    if (lane == SURGE_VEIL) {
        vec4 landing = texelFetch(coastal_spray_history, spray_landing_pixel(pixel, slot), 0);
        float elapsed = landing.w > 0.0 ? impact_clock - landing.w : -1.0;
        return SprayInstance(strike, variation, shape, scale, elapsed,
            clamp(elapsed / landing_mist_duration(scale), 0.0, 1.0), vec2(0.0), landing);
    }
    vec2 aligned_outward = read_spray_alignment(pixel, slot, strike.contact);
    int parent = lane >= SURGE_WATER_BODY ? SURGE_LEAD : lane;
    float age = impact_clock - strike.contact.x - surge_delay(parent, shape, variation);
    if (lane == SURGE_FOAM_CARD) age -= 0.09 + 0.16 * float(card) + 0.07 * variation;
    float duration = spray_duration(parent, strike.contact.z, scale, variation);
    if (panel > 0) {
        age -= fringe_delay(panel, variation, strike.shore.x);
        duration = fringe_duration(panel, strike.contact.z, variation);
    }
    return SprayInstance(strike, variation, shape, scale, age, clamp(age / duration, 0.0, 1.0), aligned_outward, vec4(0.0));
}

vec3 spray_origin(vec3 base, vec3 vertical, SprayInstance strike) {
    if (lane == SURGE_VEIL) {
        vec3 point = strike.landing.xyz + vec3(0.0, u_TideLevel, 0.0);
        return (inverse(coast_from_world) * vec4(point, 1.0)).xyz;
    }
    return base + vertical * (strike.record.contact.y + u_TideLevel);
}

struct SprayDrawPose {
    vec4 clip;
    vec3 view;
    mat3 frame;
    vec3 uv_or_radii;
    vec4 contact_or_center;
};

#include "res://world/weather/shore_impact/coastal_spray_rim.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_spray_body.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_spray_fringe.gdshaderinc"

vec3 emission_normal(vec2 aligned, vec3 original) {
    if (dot(aligned, aligned) <= 0.5) return normalize(original);
    return normalize(inverse(mat3(coast_from_world)) * vec3(aligned.x, 0.0, aligned.y));
}

vec3 clear_rock_nozzle(vec3 origin, vec3 outward, float separation, float max_travel) {
    vec3 coast = (coast_from_world * vec4(origin, 1.0)).xyz;
    coast.xz += (mat3(coast_from_world) * outward).xz * clamp(separation - spray_land_gap(coast), 0.0, max_travel);
    return (inverse(coast_from_world) * vec4(coast, 1.0)).xyz;
}

vec2 sheet_alignment(SprayInstance strike, int panel) {
    float along = strike.record.shore.x;
    if (panel == TALL_SPRAY_PANEL || panel == CLIFF_SPUME_PANEL) return vec2(along, strike.record.contact.w);
    if (lane != SPRAY_COLUMN) return vec2(along, dot(strike.aligned_outward, strike.aligned_outward));
    // Columns use the curtain alignment channel for their own projected size.
    if (panel == 0) return vec2(along, 1.0);
    float size = panel == FRINGE_SPLASH_COUNT ? mix(0.46, 0.66, strike.seed) : mix(0.67, 0.95, strike.seed);
    return vec2(clamp(along + (strike.seed - 0.5) * 0.55, -1.0, 1.0), size);
}

vec4 spray_nozzle(vec3 origin, vec3 outward, SprayInstance strike, int panel) {
    if (panel == CLIFF_SPUME_PANEL) return vec4(clear_rock_nozzle(origin, outward, 0.48, 0.75), 1.0);
    if (panel == TALL_SPRAY_PANEL) return vec4(clear_rock_nozzle(origin, outward, 0.38, 0.65), 1.0);
    if (panel > 0) return fringe_contact(origin, outward, panel, strike.seed, strike.record.contact.w, strike.record.shore.x);
    if (lane == SPRAY_COLUMN && use_spray_history) {
        float fed = 1.0 - smoothstep(1.15, 3.0, strike.record.contact.w);
        if (fed > 0.0) origin = mix(origin, clear_rock_nozzle(origin, outward, SHORE_SOFT_CONTACT_M.y, 0.30), fed);
    }
    return vec4(origin, 1.0);
}

// Each patch follows a different parcel on the crest. Only its thin spray fringe turns toward the eye.
SprayDrawPose project_foam_card(vec3 origin, vec3 outward, float age, int card, inout vec2 corner, mat4 inv_view, mat4 view, mat4 projection) {
    float across = 0.20 + 0.48 * float(card) + 0.13 * seed;
    vec2 lip = baked_lip_uv(across, life);
    vec2 span = mix(vec2(0.16, 0.29), vec2(0.26, 0.16), fract(seed + 0.61 * float(card)));
    vec2 center = lip + vec2(0.0, 0.18 * span.y);
    vec3 offset = surge_offset(wing_lip_uv(center, life), outward, local_wind(origin), age, life);
    float plume = sin(PI * life) * (0.35 + 0.65 * throw_scale);
    offset += plume * (outward * (0.45 + 0.70 * float(card)) + WORLD_UP * (0.58 - 0.25 * float(card)));
    mat3 frame = water_card_frame(origin + offset, outward, float(card), inv_view, projection);
    vec2 patch = (corner - 0.5) * span;
    vec2 meters = patch * surge_dimensions();
    vec3 world = origin + offset + frame[0] * meters.x - frame[1] * meters.y;
    vec3 coast = (coast_from_world * vec4(world, 1.0)).xyz;
    float clearance = coast.y - spray_water_height(coast.xz);
    vec3 point = (view * vec4(world, 1.0)).xyz;
    if ((card == 0) == (seed < 0.5)) corner.x = 1.0 - corner.x;
    return SprayDrawPose(projection * vec4(point, 1.0), point, mat3(view) * frame, vec3(center + patch, 0.0), vec4(coast, clearance));
}

SprayDrawPose project_mist(MistPose mist, vec2 uv, mat3 frame, mat4 view, mat4 projection, mat4 inv_projection) {
    mat3 axes = mat3(view) * frame;
    vec3 center = (view * vec4(mist.center, 1.0)).xyz;
    vec3 point;
    vec4 clip = position_mist(uv, center, mist.radii, axes, projection, inv_projection, point);
    return SprayDrawPose(clip, point, axes, mist.radii, vec4(center, mist.water_y));
}

SprayDrawPose project_spray(vec3 origin, vec3 outward, SprayInstance strike, inout vec2 mesh_uv, int vertex_id, vec2 cell,
        mat4 view, mat4 inv_view, mat4 projection, mat4 inv_projection, out float root_stretch_m) {
    root_stretch_m = 0.0;
    mat3 frame = shore_spray_frame(outward);
    if (lane == SURGE_WATER_BODY)
        return project_water_body(origin, outward, strike.age, vertex_id, frame, view, projection, mesh_uv, root_stretch_m);
    if (lane == SURGE_FOAM_CARD)
        return project_foam_card(origin, outward, strike.age, (vertex_id - BODY_VERTICES) / 4 - MAX_RIM_DROPS, mesh_uv, inv_view, view, projection);
    if (lane == SURGE_RIM_DROP) {
        ivec2 pixel = ivec2(floor(cell + float(SPRAY_FIELD_SIDE) * 0.5));
        int id = (vertex_id - BODY_VERTICES) / 4;
        return project_rim_drop(origin, outward, strike.age, id, spray_seed(pixel, strike.record.contact.x), mesh_uv,
            spray_frame(inv_view[2].xyz, outward), view, projection);
    }
    vec3 wind = local_wind(origin);
    if (mist_lane()) {
        MistPose mist = lane == SURGE_VEIL ? landing_mist(origin, outward, wind, strike.age) : impact_mist(origin, outward, wind, strike.age);
        return project_mist(mist, mesh_uv, frame, view, projection, inv_projection);
    }
    if (lane == SPRAY_COLUMN) {
        float pivot = is_cliff_spume() ? 0.38 * cliff_spume_size() : column_pivot_height(sheet_size().y);
        frame = water_card_frame(origin + WORLD_UP * pivot, outward, float(lane), inv_view, projection);
    }
    else if (lane == SPRAY_RING) frame = mat3(1.0);
    else if (!surge_sheet()) frame = spray_frame(inv_view[2].xyz, outward);
    SheetPose pose = position_sheet(origin, outward, frame, wind, strike.age, mesh_uv, inv_view, projection);
    root_stretch_m = pose.root_stretch;
    vec3 point = (view * vec4(pose.world, 1.0)).xyz;
    return SprayDrawPose(projection * vec4(point, 1.0), point, mat3(view) * frame, vec3(pose.uv, 0.0), vec4(pose.coast, pose.clearance));
}

float spray_part_weight(float distance_m, vec4 contact) {
    if (lane == SURGE_FOAM_CARD)
        return 0.76 * surge_coverage(contact) * (1.0 - smoothstep(WATER_BODY_RANGE_M.x, WATER_BODY_RANGE_M.y, distance_m));
    if (lane == SURGE_WATER_BODY || lane == SURGE_RIM_DROP) {
        vec2 range_m = lane == SURGE_WATER_BODY ? WATER_BODY_RANGE_M : RIM_DROP_RANGE_M;
        float body = water_body_energy(contact);
        float gain = lane == SURGE_WATER_BODY ? body : max(0.55 * body, crest_energy(contact));
        return gain * (1.0 - smoothstep(range_m.x, range_m.y, distance_m));
    }
    float surge = surge_coverage(contact);
    if (lane == SURGE_VEIL) surge = max(surge, water_body_energy(contact));
    if (lane >= SURGE_LEAD) return surge * surge_layer_weight(lane, form, throw_scale, seed);
    if (lane == SPRAY_COLUMN) return smoothstep(0.0, 0.06, contact.z) * (1.0 - 0.12 * surge);
    return use_spray_history ? spray_detail_weight(lane, distance_m, strength) : 1.0;
}

vec3 sheet_or_volume_coordinates(vec3 coordinates, vec3 origin, float distance_m, vec4 contact, vec4 custom) {
    if (lane != SURGE_LEAD && lane != SURGE_FLANK) return coordinates;
    if (native_crest_observer.w <= 0.0 || !use_spray_history) return coordinates;
    // Auxiliary cameras share the same near batch. Keep their own sheet when the primary observer is elsewhere.
    float range_m = max(distance_m, distance(native_crest_observer.xyz, origin));
    float share = water_body_energy(contact) * (1.0 - smoothstep(WATER_BODY_RANGE_M.x, WATER_BODY_RANGE_M.y, range_m));
    if (share > 0.0) coordinates.z = share * crest_core_weight(custom.xy, int(custom.z + 0.5) / SPRAY_LANES, contact.x);
    return coordinates;
}

float crest_lace_layer(vec2 cell, float birth, int panel) {
    ivec2 address = ivec2(floor(cell + float(SPRAY_FIELD_SIDE) * 0.5));
    float pick = spray_seed(address, birth);
    int index = (int(fract(pick * 13.73) * 4.0) + panel * (1 + int(3.0 * pick))) % 4;
    ivec4 shapes = ivec4(0, 4, 1, 8);
    if (form == SURGE_SLANT) shapes = ivec4(2, 9, 5, 4);
    else if ((lane == SPRAY_COLUMN && sheet_size().y > sheet_size().x) || form == SURGE_REEF || (form == SURGE_CROWN && seed < 0.42))
        shapes = ivec4(1, 7, 10, 5);
    else if (form == SURGE_SPILL || form == SURGE_FAN) shapes = ivec4(3, 6, 8, 11);
    if (index < 2) return float(index == 0 ? shapes.x : shapes.y);
    return float(index == 2 ? shapes.z : shapes.w);
}

bool draws_spray_part(float key) {
    if (spray_parts == 0) return true;
    int packed = int(key + 0.5);
    int part = packed % SPRAY_LANES;
    bool mist = packed < CREST_INSTANCE_BASE && (part == SPRAY_MIST || part == SURGE_VEIL);
    return spray_parts == (mist ? SPRAY_MIST_ONLY : SPRAY_SHEETS_ONLY);
}

void vertex() {
    CrestInput source = crest_input(INSTANCE_CUSTOM, MODEL_MATRIX);
    POSITION = CULLED_SPRAY_POSITION;
    if (source.weight > 0.0 && spray_activity > 0.0 && draws_spray_part(source.custom.z)) {
        int packed = int(source.custom.z + 0.5);
        bool crest = packed >= CREST_INSTANCE_BASE;
        int card = (VERTEX_ID - BODY_VERTICES) / 4 - MAX_RIM_DROPS;
        lane = crest ? (VERTEX_ID < BODY_VERTICES ? SURGE_WATER_BODY : (card < 0 ? SURGE_RIM_DROP : SURGE_FOAM_CARD)) : packed % SPRAY_LANES;
        int panel = use_spray_history && lane == SPRAY_COLUMN ? int(source.custom.w + 0.5) : 0;
        SprayInstance strike = spray_instance(source.custom, crest ? packed - CREST_INSTANCE_BASE : packed / SPRAY_LANES, card, panel);
        if (strike.record.contact.z > 0.0 && strike.age >= 0.0 && strike.life < 1.0) {
            seed = strike.seed;
            form = strike.form;
            life = strike.life;
            strength = strike.record.contact.z;
            throw_scale = strike.scale;
            shore_alignment = sheet_alignment(strike, panel);
            vec3 origin = spray_origin(source.base, MODEL_MATRIX[1].xyz, strike);
            float distance_m = distance(INV_VIEW_MATRIX[3].xyz, origin);
            part_weight = source.weight * spray_part_weight(distance_m, strike.record.contact);
            if (panel == CLIFF_SPUME_PANEL) part_weight = source.weight * cliff_spume_opacity * cliff_spume_weight(strike.record.contact, seed);
            else if (panel == TALL_SPRAY_PANEL) part_weight *= tall_spray_opacity * tall_spray_weight(strike.record.contact);
            else if (panel > 0) part_weight *= fringe_visibility(panel, distance_m, strike.record.contact);
            if (part_weight > 0.0 && panel >= TALL_SPRAY_PANEL) {
                ivec2 cell = ivec2(floor(source.custom.xy + 0.5 * float(SPRAY_FIELD_SIDE)));
                ivec2 aligned = spray_alignment_pixel(cell, packed / SPRAY_LANES);
                if (aligned.y < textureSize(coastal_spray_history, 0).y) {
                    vec2 overlap = texelFetch(coastal_spray_history, aligned, 0).zw;
                    part_weight /= 1.0 + (panel == CLIFF_SPUME_PANEL ? overlap.x : overlap.y);
                }
            }
            if (part_weight > 0.0) {
                vec3 outward = emission_normal(strike.aligned_outward, source.outward);
                vec4 nozzle = spray_nozzle(origin, outward, strike, panel);
                origin = nozzle.xyz;
                part_weight *= nozzle.w;
                vec2 uv = surge_sheet() ? surge_cutout_uv(VERTEX_ID % SHEET_VERTEX_COUNT) : (lane == SPRAY_COLUMN ? UV : UV2);
                bool square_card = panel == TALL_SPRAY_PANEL || panel == CLIFF_SPUME_PANEL;
                if (square_card) uv = square_spray_uv(VERTEX_ID);
                SprayDrawPose pose = project_spray(origin, outward, strike, uv, VERTEX_ID, source.custom.xy, VIEW_MATRIX,
                        INV_VIEW_MATRIX, PROJECTION_MATRIX, INV_PROJECTION_MATRIX, UV2.y);
                UV = uv;
                if (!square_card && (water_sheet() || lane == SURGE_WATER_BODY))
                    UV2.x = crest_lace_layer(source.custom.xy, strike.record.contact.x, lane == SURGE_FOAM_CARD ? card : panel + int(lane == SURGE_FLANK));
                sheet_frame = pose.frame;
                spray_uv_or_mist_radii = sheet_or_volume_coordinates(pose.uv_or_radii, origin, distance_m, strike.record.contact, source.custom);
                spray_contact_or_mist_center = pose.contact_or_center;
                VERTEX = pose.view;
                POSITION = part_weight > 0.0 ? pose.clip : CULLED_SPRAY_POSITION;
            }
        }
    }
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
    float height_above_root = (ATLAS_WATERLINE_V - spray_uv().y) * sheet_size().y;
    float root_gap = spray_contact_or_mist_center.w - height_above_root;
    float exposed = smoothstep(ROOT_EXPOSURE_M.x, ROOT_EXPOSURE_M.y, root_gap);
    // Keep an exposed curtain soft over a physical depth even when its displayed height is small.
    float exposed_width = clamp(DRAINING_ROOT_HEIGHT_M.x / sheet_size().y, ROOT_FEATHER_UV.y, 0.32);
    float width = mix(ROOT_FEATHER_UV.x, exposed_width, exposed);
    // Each advected frame carries its own baked waterline.
    vec2 height = ATLAS_WATERLINE_V - frame_v;
    vec2 coverage = smoothstep(vec2(0.0), vec2(width), height);
    if (surge_sheet()) {
        vec2 dry_root = 1.0 - smoothstep(vec2(DRAINING_ROOT_HEIGHT_M.x), vec2(DRAINING_ROOT_HEIGHT_M.y), height * sheet_size().y);
        coverage *= 1.0 - 0.28 * exposed * dry_root;
    }
    return coverage;
}

struct SheetSample {
    float density;
    vec3 positive;
    vec3 negative;
    vec3 normal;
    float wet_core;
    float depth_m;
};

vec2 offset_within_frame(vec2 atlas_uv, vec2 offset, vec2 tiles) {
    vec2 tile = floor(atlas_uv * tiles);
    return (tile + clamp(atlas_uv * tiles - tile + offset, vec2(0.5 / TILE_PIXELS), vec2(1.0 - 0.5 / TILE_PIXELS))) / tiles;
}

float diffuse_frame_density(sampler2D field, vec2 coord, vec2 tiles, float lod) {
    // Include both trilinear footprints in the guard so adjacent animation frames never bleed in.
    float guard = 0.5 * exp2(ceil(lod)) / TILE_PIXELS;
    vec2 tile = coord * tiles;
    vec2 center = floor(tile) + clamp(fract(tile), vec2(guard), vec2(1.0 - guard));
    return textureLod(field, center / tiles, lod).r;
}

float column_release(vec2 uv, float height_m) {
    if (lane != SPRAY_COLUMN && !surge_sheet()) return 0.0;
    float released = returning_spray_fraction(uv.y);
    if (!surge_sheet() || released <= 0.0) return released;
    float height_above_foot = (ATLAS_WATERLINE_V - uv.y) * height_m;
    float gap = spray_contact_or_mist_center.w - height_above_foot;
    return released * smoothstep(ROOT_EXPOSURE_M.x, ROOT_EXPOSURE_M.y, gap);
}

float returning_column_density(float liquid, float released, vec2 uv, AdvectedSprayFrames frames,
        vec2 atlas_tiles, sampler2D density_map) {
    if (released <= 0.0) return liquid;
    // At level six a 192 px tile still occupies three whole texels.
    float lod = min(6.0, dispersed_mip(uv * TILE_PIXELS, AEROSOL_FRAME_LOD));
    float haze = mix(diffuse_frame_density(density_map, frames.earlier, atlas_tiles, lod),
        diffuse_frame_density(density_map, frames.later, atlas_tiles, lod), frames.blend);
    vec2 cloud_uv = uv;
    // Late FLIP frames contain a shorter plume above the baked waterline.
    if (lane == SPRAY_COLUMN) cloud_uv.y = 1.0 - (ATLAS_WATERLINE_V - uv.y) / mix(1.0, 0.42, released);
    float pockets = returning_mist_cover(cloud_uv, returning_mist_billows(uv));
    return mix(liquid, mix(haze, liquid, 0.27) * pockets, released);
}

vec2 core_densities(AdvectedSprayFrames frames, vec3 first, vec3 next, vec2 tiles, vec3 view,
        float near_weight, sampler2D field) {
    vec2 skin = vec2(first.r, next.r);
    if (near_weight <= 0.0 || surge_core_depth_m <= 0.0 || max(first.g, next.g) <= 0.0) return skin;
    vec2 weights = skin * vec2(1.0 - frames.blend, frames.blend);
    vec2 section = (first.gb * weights.x + next.gb * weights.y) / max(dot(weights, vec2(1.0)), MIN_SPRAY_ALPHA);
    float entry = view.z >= 0.0 ? section.y : section.y - section.x;
    float depth_m = (0.65 * section.x + 0.25 * abs(entry - 0.5)) * surge_core_depth_m;
    vec2 slope = vec2(-view.x, view.y) / max(abs(view.z), 0.32);
    vec2 shift = clamp(slope * (near_weight * depth_m) / sheet_size(), vec2(-0.08), vec2(0.08));
    vec2 core = vec2(texture(field, offset_within_frame(frames.earlier, shift, tiles)).r,
        texture(field, offset_within_frame(frames.later, shift, tiles)).r);
    return mix(skin, core, 0.65 * near_weight * smoothstep(vec2(0.10), vec2(0.62), skin));
}

SheetSample column_sample(vec2 uv, float variant, vec2 atlas_tiles, float distance_m, vec3 local_view, sampler2D density_map,
        sampler2D flow_map, sampler2D normals, sampler2D light_positive, sampler2D light_negative) {
    vec2 uv_dx = dFdx(uv);
    vec2 uv_dy = dFdy(uv);
    float lod = 1.0 - smoothstep(DISTANT_SHEET_RANGE_M.x, DISTANT_SHEET_RANGE_M.y, distance_m);
    AdvectedSprayFrames frames = advected_spray_frames(uv, variant, atlas_tiles, flow_map, lod);
    float parallax = surge_sheet() ? 1.0 - smoothstep(CORE_PARALLAX_RANGE_M.x, CORE_PARALLAX_RANGE_M.y, distance_m) : 0.0;
    vec3 first = texture(density_map, frames.earlier).rgb, next = texture(density_map, frames.later).rgb;
    vec2 densities = core_densities(frames, first, next, atlas_tiles, local_view, parallax, density_map);
    densities *= atlas_root_feather(frames.root_v);
    vec2 weighted = densities * vec2(1.0 - frames.blend, frames.blend);
    float density = weighted.x + weighted.y;
    vec2 metres = sheet_size();
    float released = column_release(uv, metres.y);
    if (density <= MIN_SPRAY_ALPHA && released <= 0.0)
        return SheetSample(0.0, SOFT_SPRAY_POSITIVE_LIGHT, SOFT_SPRAY_NEGATIVE_LIGHT, vec3(0.0, 0.0, 1.0), 0.0, 0.0);
    vec2 weights = weighted / max(density, 0.001);
    vec3 positive = SOFT_SPRAY_POSITIVE_LIGHT, negative = SOFT_SPRAY_NEGATIVE_LIGHT;
    if (lod > 0.0) {
        positive = mix(positive, texture(light_positive, frames.earlier).rgb * weights.x + texture(light_positive, frames.later).rgb * weights.y, lod);
        negative = mix(negative, texture(light_negative, frames.earlier).rgb * weights.x + texture(light_negative, frames.later).rgb * weights.y, lod);
    }
    float footprint = max(length(uv_dx), length(uv_dy)) * NORMAL_TILE_PIXELS;
    float resolved = 1.0 - smoothstep(NORMAL_FILTER_TEXELS.x, NORMAL_FILTER_TEXELS.y, footprint);
    vec3 normal = column_normal(normals, frames.earlier, frames.later, atlas_tiles, weights,
        lod * resolved * smoothstep(0.012, 0.12, density));
    SprayDetail detail = spray_detail(uv, uv_dx, uv_dy, frames.velocity, metres, density, distance_m);
    vec2 shell = lane == SPRAY_COLUMN ? sheet_shell_tilt(uv, ATLAS_WATERLINE_V, 0.52) : vec2(0.0);
    normal = normalize(normal + vec3(detail.tilt * (1.0 - released) + shell, 0.0));
    // The atlas stores the 10–90% mass interval as a fraction of the bake depth.
    float volume_m = BAKED_DEPTH_M * metres.x / (surge_sheet() ? SURGE_BAKE_WIDTH_M : FLIP_BAKE_WIDTH_M);
    float depth_m = volume_m * dot(vec2(first.g, next.g), weights);
    density = returning_column_density(min(1.0, density * detail.coverage), released, uv, frames, atlas_tiles, density_map);
    return SheetSample(density, mix(positive, SOFT_SPRAY_POSITIVE_LIGHT, released),
        mix(negative, SOFT_SPRAY_NEGATIVE_LIGHT, released), normal, detail.wet_core * (1.0 - released), depth_m);
}

SheetSample mirror_sheet(SheetSample sheet) {
    float right = sheet.positive.x;
    sheet.positive.x = sheet.negative.x;
    sheet.negative.x = right;
    sheet.normal.x = -sheet.normal.x;
    return sheet;
}

vec2 tall_spray_uv(vec2 uv, vec2 flow) {
    float tip = clamp((TALL_WATERLINE_V - uv.y) / TALL_WATERLINE_V, 0.0, 1.0);
    float falling = smoothstep(0.43, 0.96, life);
    float fold = sin(uv.y * 10.0 + seed * TAU - life * 6.1);
    uv.x += tip * ((0.016 + 0.021 * falling) * fold + shore_alignment.x * (0.35 - life) * 0.065);
    uv.y += tip * ((0.011 + 0.025 * falling) * sin(uv.x * 12.0 - life * 5.3 + seed * TAU));
    return uv - (0.8 + 1.2 * tip) * flow;
}

SheetSample tall_spray_sample(vec2 uv, float distance_m, vec3 local_view) {
    vec2 uv_dx = dFdx(uv);
    vec2 uv_dy = dFdy(uv);
    int shape = form - TALL_SPRAY_FORM_BASE;
    bool mirror = abs(shore_alignment.x) > 0.18 ? ((shore_alignment.x < 0.0) != (shape == 1)) : fract(seed * 11.3) < 0.5;
    if (mirror) {
        uv.x = 1.0 - uv.x;
        uv_dx.x = -uv_dx.x;
        uv_dy.x = -uv_dy.x;
        local_view.x = -local_view.x;
    }
    // The live FLIP flow breaks up the photographed apex while its large-scale motion remains ballistic.
    vec2 flow_uv = mix(vec2(0.24, 0.38), vec2(0.76, 0.94), uv);
    AdvectedSprayFrames frames = advected_spray_frames(flow_uv, float(shape % 4), SPRAY_ATLAS_TILES, spray_flow, 1.0);
    vec2 film = tall_spray_uv(uv, frames.velocity);
    vec4 water = texture(tall_spray_shapes, vec3(film, float(shape)));
    float released = returning_spray_fraction(film.y);
    if (water.a <= MIN_SPRAY_ALPHA && released <= 0.0)
        return SheetSample(0.0, SOFT_SPRAY_POSITIVE_LIGHT, SOFT_SPRAY_NEGATIVE_LIGHT, vec3(0.0, 0.0, 1.0), 0.0, 0.0);
    float lightness = sqrt(clamp(dot(water.rgb, vec3(0.21, 0.72, 0.07)), 0.0, 1.0));
    vec2 metres = tall_sheet_size();
    vec2 parallax = clamp(vec2(-local_view.x, local_view.y) / max(abs(local_view.z), 0.42), vec2(-0.7), vec2(0.7)) * (0.04 * water.a);
    vec3 parcel = vec3((film + parallax) * metres * vec2(0.53, 0.32), seed * 8.0) + life * vec3(0.11, 0.54, 0.70);
    vec2 billow = texture(spray_billows, parcel).rg;
    float tail = smoothstep(0.47, 0.95, life);
    float density = water.a * (0.45 + 0.55 * lightness);
    density *= smoothstep(0.03, 0.14 + 0.54 * tail, lightness * 0.48 + billow.r * 0.52);
    float root = 1.0 - smoothstep(0.89, TALL_WATERLINE_V + 0.012, film.y);
    float edge_break = (1.0 - smoothstep(0.18, 0.72, water.a)) * smoothstep(0.08, 0.45, TALL_WATERLINE_V - film.y);
    density *= root * mix(0.78, 1.0, lightness) * mix(1.0, 0.45 + 0.72 * billow.g, edge_break);
    if (released > 0.0) {
        vec2 eddy = returning_mist_billows(film);
        vec2 dispersed_uv = film + (eddy - 0.5) * vec2(0.072, 0.085) * released;
        float lod = dispersed_mip(dispersed_uv * vec2(textureSize(tall_spray_shapes, 0).xy), 4.75);
        float haze = textureLod(tall_spray_shapes, vec3(dispersed_uv, float(shape)), lod).a;
        float pockets = returning_mist_cover(uv, eddy);
        density = mix(density, mix(haze, density, 0.24) * pockets, released);
    }
    SprayDetail detail = spray_detail(film, uv_dx, uv_dy, frames.velocity, metres, density, distance_m);
    vec2 shell_tilt = sheet_shell_tilt(uv, TALL_WATERLINE_V, 0.72) + (billow - 0.5) * 0.42;
    vec3 relief = normalize(vec3(detail.tilt * (1.0 - released) + shell_tilt, 1.0));
    vec3 plus = mix(texture(spray_light_positive, frames.earlier).rgb, texture(spray_light_positive, frames.later).rgb, frames.blend);
    vec3 minus = mix(texture(spray_light_negative, frames.earlier).rgb, texture(spray_light_negative, frames.later).rgb, frames.blend);
    float depth_m = TALL_PLUME_DEPTH_RATIO * min(metres.x, metres.y) * sqrt(density);
    float wet = max(detail.wet_core, (1.0 - lightness) * density) * (1.0 - released);
    SheetSample jet = SheetSample(density * mix(detail.coverage, 1.0, released), mix(SOFT_SPRAY_POSITIVE_LIGHT, plus, 0.34),
        mix(SOFT_SPRAY_NEGATIVE_LIGHT, minus, 0.34), relief, wet, depth_m);
    return mirror ? mirror_sheet(jet) : jet;
}

SheetSample impact_column(vec2 uv, float distance_m, vec3 view, float layer) {
    vec3 local_view = transpose(sheet_frame) * view;
    if (is_tall_spray()) return tall_spray_sample(uv, distance_m, local_view);
    vec2 uv_dx = dFdx(uv);
    vec2 uv_dy = dFdy(uv);
    // One grid cell contains several rock facets. A broad strike can catch the adjacent face.
    float along = shore_alignment.x;
    float oblique = clamp(abs(along) + mix(0.20, -0.10, seed), 0.0, 1.0);
    const vec3 ANGLE_MIDPOINT_SINES = vec3(0.105, 0.326, 0.485);
    int variant = int(dot(step(ANGLE_MIDPOINT_SINES, vec3(oblique)), vec3(1.0)));
    if (!use_spray_history) variant = int(floor(seed * 4.0));
    bool strikes_left = abs(along) > 0.10 ? along < 0.0 : fract(seed * 11.73) < 0.5;
    bool mirror = use_spray_history && ((variant == 2) != strikes_left);
    if (mirror) {
        uv.x = 1.0 - uv.x;
        uv_dx.x = -uv_dx.x;
        uv_dy.x = -uv_dy.x;
    }
    SheetSample sheet = column_sample(uv, float(variant), SPRAY_ATLAS_TILES, distance_m, local_view,
        spray_density, spray_flow, spray_normal, spray_light_positive, spray_light_negative);
    if (sheet.density > MIN_SPRAY_ALPHA && distance_m < FILAMENT_NEAR_RANGE_M.y) {
        vec2 drift = vec2(0.048 * sin(seed * TAU + 4.0 * uv.y + 2.0 * life), 0.08 * sin(PI * life));
        vec4 lace = textureGrad(crest_lace_variants, vec3(uv + drift, layer), uv_dx, uv_dy);
        float froth = lace.a * (0.40 + 0.60 * lace.g);
        float fringe = smoothstep(0.04, 0.48, ATLAS_WATERLINE_V - uv.y) * (1.0 - smoothstep(0.26, 0.84, sheet.density));
        sheet.density *= mix(1.0, 0.36 + 0.80 * froth, fringe * (1.0 - smoothstep(10.0, FILAMENT_NEAR_RANGE_M.y, distance_m)));
    }
    return mirror ? mirror_sheet(sheet) : sheet;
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

vec3 spray_opaque_hit(vec2 screen, mat4 inv_projection) {
    return spray_unproject(screen, textureLod(opaque_depth, screen, 0.0).r, inv_projection);
}

#ifndef COASTAL_HALF_PASS
float sheet_depth_fade(vec2 screen, float front_z, mat4 inv_projection, float thickness_z) {
    return smoothstep(0.0, max(THIN_SHEET_CONTACT_M, thickness_z), front_z - spray_opaque_hit(screen, inv_projection).z);
}
#endif

SheetSample folded_surge(vec2 uv, float distance_m, vec3 view) {
    float direction = surge_side() < 0.0 ? -1.0 : 1.0;
    vec3 axis = transpose(sheet_frame) * view;
    if (distance_m < CORE_PARALLAX_RANGE_M.y) {
        vec3 normal = normalize(vec3(-wing_slopes(uv), 1.0));
        vec3 right = normalize(vec3(1, 0, 0) - normal * normal.x);
        axis = transpose(mat3(right, cross(normal, right), normal)) * axis;
    }
    axis.x *= direction;
    uv.x = 0.5 + (uv.x - 0.5) * direction;
    uv += surge_uv_fold(uv, life);
    SheetSample sheet = column_sample(uv, float(surge_variant()), SURGE_ATLAS_TILES, distance_m, axis, surge_density, surge_flow,
        surge_normal, surge_light_positive, surge_light_negative);
    return direction < 0.0 ? mirror_sheet(sheet) : sheet;
}

float whitewater_fringe(vec2 uv, vec2 billow) {
    float across = 2.0 * abs(uv.x - 0.5);
    vec2 fringe = vec2(uv.y, ATLAS_WATERLINE_V - uv.y) - WHITEWATER_CORNER_TRIM_UV * across * across;
    float edge = min(min(uv.x, 1.0 - uv.x), min(fringe.x, fringe.y));
    float erosion = 0.081 * (1.0 - billow.r) - 0.058 * (billow.g - 0.5);
    return smoothstep(0.0, WHITEWATER_FRINGE_UV, edge - erosion);
}

float whitewater_density(float baked, vec2 uv, vec3 coast, float distance_m, float layer) {
    float detail_weight = 1.0 - smoothstep(WHITEWATER_DETAIL_RANGE_M.x, WHITEWATER_DETAIL_RANGE_M.y, distance_m);
    if (detail_weight <= 0.0) return baked;
    float pixel_m = max(length(dFdx(coast)), length(dFdy(coast)));
    vec2 uv_dx = dFdx(uv) * vec2(1.25, 1.10);
    vec2 uv_dy = dFdy(uv) * vec2(1.25, 1.10);
    if (baked <= MIN_SPRAY_ALPHA) return 0.0;
    float resolved = 1.0 - smoothstep(WHITEWATER_FILTER_M.x, WHITEWATER_FILTER_M.y, pixel_m);
    if (resolved <= 0.0) return baked;
    // Turning a frozen sheet toward a new observer must not advect its foam through world-space noise.
    vec2 water = surge_plane(uv, surge_dimensions());
    vec3 flow = vec3(water * vec2(0.28, 0.21), 0.0) + vec3(0.21, 0.43, 1.17) * seed;
    flow.y -= 0.18 * life;
    vec2 billow = texture(spray_billows, flow).rg;
    float folds = smoothstep(0.31, 0.68, billow.r + 0.21 * (billow.g - 0.5));
    float froth = mix(0.62, 1.09, folds) * mix(0.86, 1.06, billow.g) * whitewater_fringe(uv, billow);
    float fringe = smoothstep(0.12, 0.60, surge_crown(uv.y)) * (1.0 - smoothstep(0.12, 0.80, baked));
    vec2 lace_uv = (uv - vec2(0.5, ATLAS_WATERLINE_V)) * vec2(1.25, 1.10) + vec2(0.5, 0.94);
    float lace = textureGrad(crest_lace_variants, vec3(lace_uv + (billow - 0.5) * 0.045, layer), uv_dx, uv_dy).a;
    froth *= mix(1.0, mix(0.62, 1.19, lace), fringe);
    return mix(baked, min(1.0, baked * froth), detail_weight * resolved);
}

SheetSample soft_spray_sample(float density) {
    return SheetSample(density, SOFT_SPRAY_POSITIVE_LIGHT, SOFT_SPRAY_NEGATIVE_LIGHT, vec3(0.0, 0.0, 1.0), 0.0, 0.0);
}

SheetSample sample_sheet(vec2 uv, float distance_m, vec3 view, float lace_layer) {
    if (surge_sheet()) {
        SheetSample sheet = folded_surge(uv, distance_m, view);
        sheet.density = whitewater_density(sheet.density, uv, spray_contact_or_mist_center.xyz, distance_m, lace_layer);
        return sheet;
    }
    if (lane == SPRAY_COLUMN) return impact_column(uv, distance_m, view, lace_layer);
    if (lane == SURGE_FOAM_CARD)
        return column_sample(uv, float(surge_variant()), SURGE_ATLAS_TILES, distance_m, transpose(sheet_frame) * view,
            surge_density, surge_flow, surge_normal, surge_light_positive, surge_light_negative);
    if (lane == SURGE_RIM_DROP) {
        float edge = length((uv - 0.5) * vec2(2.1, 2.0));
        float width = clamp(fwidth(edge), 0.04, 0.38);
        return soft_spray_sample(1.0 - smoothstep(0.8 - width, 0.8 + width, edge));
    }
    return soft_spray_sample(lane == SPRAY_RING ? ring_density(uv) : droplet_density(uv));
}

float surge_edge_fade(vec2 uv) {
    float side = min(uv.x, 1.0 - uv.x);
    return smoothstep(0.0, SURGE_EDGE_FADE_UV, min(uv.y, side));
}

float spray_temporal_envelope() {
    if (lane == SURGE_RIM_DROP) return 1.0;
    if (lane == SURGE_VEIL) return landing_mist_envelope(life);
    vec2 rise = vec2(0.0, 0.095);
    float fall = 0.65;
    if (mist_lane()) {
        rise = vec2(0.025, 0.31);
        fall = 0.57;
    } else if (surge_sheet()) {
        rise.y = mix(0.18, 0.21, seed);
        fall = 0.88;
    }
    return smoothstep(rise.x, rise.y, life) * (1.0 - smoothstep(fall, 1.0, life));
}

float spray_envelope(float gain, vec2 uv) {
    if (lane == SURGE_RIM_DROP) return spray_uv_or_mist_radii.z * part_weight;
    if (surge_sheet()) gain *= surge_edge_fade(uv);
    if (water_sheet()) gain *= 1.0 - smoothstep(1.0 - SHEET_BOTTOM_FEATHER_UV, 1.0, uv.y);
    return gain * part_weight;
}

vec3 relit_spray_normal(vec3 relief) {
    if (!surge_sheet()) return normalize(sheet_frame * relief);
    // The sparse curtain mesh exposes its triangle edges under steep lighting if we use face normals.
    vec3 front = normalize(sheet_frame * vec3(-wing_slopes(spray_uv()), 1.0));
    vec3 right = normalize(sheet_frame[0] - front * dot(front, sheet_frame[0]));
    return normalize(mat3(right, cross(front, right), front) * relief);
}

float spray_water_contact_alpha(float view_z, out float live_clearance) {
    float clearance = spray_contact_or_mist_center.w;
    live_clearance = clearance;
    bool refined_lane = water_sheet() || lane == SURGE_WATER_BODY;
#ifndef COASTAL_HALF_PASS
    bool close_sheet = surge_sheet() || lane == SURGE_WATER_BODY || abs(view_z) < 40.0;
    float refine_limit = (surge_sheet() || lane == SURGE_WATER_BODY) ? CURTAIN_CONTACT_REFINE_M.y
        : ((is_tall_spray() || is_cliff_spume()) ? 0.85 : 0.45);
    if (use_spray_history && refined_lane && close_sheet && clearance < refine_limit) {
        // Close to the waves, interpolated vertex heights can leave opaque coverage right at the hardware depth cut.
        vec3 coast = spray_contact_or_mist_center.xyz;
        float surface_y = lane == SURGE_WATER_BODY ? spray_water_height(coast.xz) : spray_water_height_fast(coast.xz);
        float sampled_clearance = coast.y - surface_y;
        float refine_start = min(CURTAIN_CONTACT_REFINE_M.x, 0.45 * refine_limit);
        float vertex_weight = smoothstep(refine_start, refine_limit, clearance);
        float refined = mix(min(clearance, sampled_clearance), clearance, vertex_weight);
        live_clearance = refined;
        float foam_edge = (lane == SURGE_WATER_BODY || is_cliff_spume()) ? 0.0
            : (surge_sheet() ? 0.12 : 0.08) * sin(coast.x * 2.7 + coast.z * 2.3 + seed * TAU - life * 4.0);
        vec2 fade_m = lane == SURGE_WATER_BODY ? BODY_WATER_FADE_M
            : (is_cliff_spume() ? vec2(-0.08, 0.52) : (surge_sheet() ? CURTAIN_WATER_FADE_M : vec2(-0.04, 0.24)));
        return smoothstep(fade_m.x, fade_m.y, refined + foam_edge);
    }
#endif
    return smoothstep(-0.09, surge_sheet() ? 0.36 : (is_cliff_spume() ? 0.42 : 0.14), clearance);
}

float spray_contact_alpha(float view_z, out float live_clearance) {
    float water = spray_water_contact_alpha(view_z, live_clearance);
    if (!use_spray_history || water <= MIN_SPRAY_ALPHA) return water;
    float gap = spray_land_gap(spray_contact_or_mist_center.xyz);
    return water * smoothstep(SHORE_SOFT_CONTACT_M.x, SHORE_SOFT_CONTACT_M.y, gap);
}

float cliff_spume_coverage(float thickness, vec2 screen, float view_z, mat4 inv_projection,
        float root_stretch_m, out float live_clearance) {
    float alpha = (1.0 - exp(-SPUME_EXTINCTION * thickness * part_weight * spray_activity)) * cliff_spume_contour(spray_uv());
    if (root_stretch_m > 0.0) alpha *= 0.55 / (0.55 + root_stretch_m);
    if (alpha < MIN_SPRAY_ALPHA) discard;
    alpha *= spray_water_contact_alpha(view_z, live_clearance);
    if (alpha < MIN_SPRAY_ALPHA) discard;
    vec4 contact = spray_contact_or_mist_center;
    alpha *= smoothstep(-0.04, 0.95, spray_land_gap(contact.xyz));
#ifndef COASTAL_HALF_PASS
    alpha *= smoothstep(0.0, 1.10, view_z - spray_opaque_hit(screen, inv_projection).z);
#endif
    return alpha;
}

float sheet_coverage(vec2 screen, vec3 view_point, vec3 view, mat4 inv_projection, float lace_layer,
        float root_stretch_m, float temporal, out SheetSample sheet, out float live_clearance) {
    vec2 uv = spray_uv();
    if (surge_sheet() && (any(lessThan(uv, vec2(0))) || any(greaterThan(uv, vec2(1))))) discard;
    sheet = sample_sheet(uv, length(view_point), view, lace_layer);
    float coverage = sheet.density * spray_envelope(temporal, uv) * spray_activity;
    if (lane == SPRAY_COLUMN && root_stretch_m > 0.0) coverage *= 0.55 / (0.55 + root_stretch_m);
    if (coverage < MIN_SPRAY_ALPHA) discard;
    coverage *= spray_contact_alpha(view_point.z, live_clearance);
    if (coverage == 0.0) discard;
#ifndef COASTAL_HALF_PASS
    coverage *= sheet_depth_fade(screen, view_point.z, inv_projection, use_spray_history ? sheet.depth_m * view.z : 0.0);
#endif
    if (water_sheet() && spray_uv_or_mist_radii.z > 0.0) {
        float dense = smoothstep(0.06, 0.55, sheet.density);
        // Keep the bright, torn lip from the atlas above the denser native water underneath.
        float core = 1.0 - smoothstep(0.18, 0.68, surge_crown(uv.y));
        coverage *= 1.0 - spray_uv_or_mist_radii.z * dense * mix(0.24, lane == SURGE_LEAD ? 0.88 : 0.67, core);
    }
    return coverage;
}

float mist_coverage(vec2 screen, ivec2 pixel, mat4 inv_projection, mat4 inv_view, mat4 view, mat4 projection,
        float envelope, out MistTrace trace, out float depth) {
    SprayRay ray = spray_view_ray(screen, inv_projection, inv_view);
    float opaque_range = dot(spray_opaque_hit(screen, inv_projection) - ray.view_origin, ray.view_direction);
    trace = integrate_mist(ray, opaque_range, mat3(view), pixel, envelope);
    float coverage = trace.opacity * envelope * spray_activity;
    if (coverage < MIN_SPRAY_ALPHA) discard;
#ifdef COASTAL_HALF_PASS
    depth = spray_fragment_depth(ray.origin + ray.direction * trace.front_m, view, projection);
#endif
    return coverage;
}

vec3 foam_sky_fill(float aeration) {
    float skylight = dot(coastal_sky_fill, vec3(0.2126, 0.7152, 0.0722));
    // Multiple scattering across air-water bubbles desaturates deep sky fill toward crisp silvery-white foam.
    return mix(coastal_sky_fill, vec3(skylight * 1.16), clamp(aeration, 0.0, 0.76));
}

vec3 spray_albedo(SheetSample sheet, float live_clearance_m) {
    // Aerated saltwater takes most of its colour from the sky; dense liquid and wave-entry collars carry North Sea teal.
    vec3 foam = mix(vec3(0.82, 0.86, 0.88), vec3(0.96, 0.98, 0.99), sheet.density);
    vec3 color = foam * mix(vec3(1.0), WET_CORE_TINT, sheet.wet_core);
    if (use_spray_history && water_sheet()) {
        float collar = (1.0 - smoothstep(0.05, 0.85, live_clearance_m)) * smoothstep(0.16, 0.78, sheet.density);
        color = mix(color, vec3(0.56, 0.77, 0.77), 0.28 * collar);
    }
    return color;
}

vec3 rim_drop_normal() {
    vec2 tilt = (spray_uv() - 0.5) * vec2(1.7, -1.7);
    return normalize(sheet_frame * vec3(tilt, sqrt(max(0.02, 1.0 - dot(tilt, tilt)))));
}

float airborne_surface(vec2 screen, vec3 pixel, vec3 point, vec3 view, mat4 inv_projection, mat4 inv_view,
        mat4 view_matrix, mat4 projection, float lace_layer, float root_stretch_m,
        out SheetSample sheet, out MistLighting mist, out float live_clearance, inout float depth) {
    mist = MistLighting(0.0, 0.0, 1.0);
    live_clearance = spray_contact_or_mist_center.w;
    float temporal = spray_temporal_envelope();
    // Only the flat lifetime rejects the primitive here. UV feathering must retain neighboring derivatives.
    if (temporal == 0.0) discard;
    if (!mist_lane()) return sheet_coverage(screen, point, view, inv_projection, lace_layer, root_stretch_m, temporal, sheet, live_clearance);
    MistTrace trace;
    float envelope = spray_envelope(temporal, spray_uv());
    float alpha = mist_coverage(screen, ivec2(pixel.xy), inv_projection, inv_view, view_matrix, projection, envelope, trace, depth);
    sheet = soft_spray_sample(trace.opacity);
    mist = trace.light;
    return alpha;
}

float airborne_sky(SheetSample sheet, float ambient, vec3 normal, vec3 sky_up) {
    float fill = mix(0.42, 0.96, sheet.positive.y) * ambient;
    if (surge_sheet()) fill *= mix(0.92, 1.34, sheet.density);
    if (water_sheet()) {
        fill *= 1.0 + COLUMN_SKY_RELIEF * dot(normal - sheet_frame[2], sky_up);
        if (use_spray_history) {
            float waterline_v = is_tall_spray() ? TALL_WATERLINE_V : ATLAS_WATERLINE_V;
            float tip = clamp((waterline_v - spray_uv().y) / waterline_v, 0.0, 1.0);
            fill *= mix(0.84, 1.04, smoothstep(0.0, 0.55, tip));
        }
    }
    return fill;
}

float body_coverage(float opacity, vec2 screen, float view_z, mat4 inv_projection) {
    float base = opacity * part_weight * spray_activity * smoothstep(0.0, 0.065, life) * (1.0 - smoothstep(0.88, 1.0, life));
    if (base < MIN_SPRAY_ALPHA) discard;
    float unused_clearance;
    float contact = spray_contact_alpha(view_z, unused_clearance);
    if (contact == 0.0) discard;
#ifndef COASTAL_HALF_PASS
    contact *= sheet_depth_fade(screen, view_z, inv_projection, 0.0);
#endif
    return base * contact;
}

vec4 foam_card_lace(vec2 uv, float layer) {
    vec2 local = 2.0 * uv - 1.0;
    float returning = wing_fall(life);
    vec2 stretch = mix(vec2(1.15, 1.13), vec2(0.91, 0.88), returning);
    float tip = 1.0 - uv.y;
    vec2 fold = tip * vec2(0.16 * sin(4.8 * local.y + life * 4.9 + seed * TAU),
        0.13 * sin(3.3 * local.x - life * 4.2 + seed * TAU));
    vec3 coordinate = vec3(0.5 + 0.5 * (local * stretch + fold), layer);
    vec4 lace = texture(crest_lace_variants, coordinate);
    float released = returning_spray_fraction(uv.y);
    if (released > 0.0) {
        float lod = dispersed_mip(coordinate.xy * vec2(textureSize(crest_lace_variants, 0).xy), 4.0);
        float dispersed = textureLod(crest_lace_variants, coordinate, lod).a;
        lace.a = mix(lace.a, dispersed * returning_mist_cover(uv, returning_mist_billows(uv)), released);
    }
    vec2 edge = smoothstep(vec2(0.0), vec2(0.16), 1.0 - abs(local));
    lace.a *= edge.x * edge.y;
    return lace;
}

void fragment() {
    if (part_weight == 0.0 || spray_activity == 0.0) discard;
    SheetSample sheet;
    MistLighting mist;
    float depth = FRAGCOORD.z;
    float live_clearance = spray_contact_or_mist_center.w;
    vec3 sky_up = mat3(VIEW_MATRIX) * WORLD_UP;
    if (lane == SURGE_WATER_BODY) {
        if (!FRONT_FACING) discard;
        BodySurface body = breaker_surface(VIEW, UV, UV2.x, UV2.y, spray_contact_or_mist_center.xyz);
        ALPHA = body_coverage(body.opacity, SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX);
        NORMAL = body.normal;
        ALBEDO = body.color;
        float hemi = mix(0.34, 1.06, 0.5 + 0.5 * dot(NORMAL, sky_up));
        vec3 sky_sheen = coastal_sky_fill * (0.48 * body.fresnel * (1.0 - 0.72 * body.foam));
        EMISSION = ALBEDO * foam_sky_fill(0.58 * body.foam) * hemi * mix(0.62, 1.0, body.positive.y) + sky_sheen;
        positive_light = vec4(body.positive, body.foam);
        negative_light = vec4(body.negative, 0.0);
    } else if (is_cliff_spume()) {
        vec4 volume = cliff_spume_sample(spray_uv(), transpose(sheet_frame) * VIEW, length(VERTEX));
        ALPHA = cliff_spume_coverage(volume.r, SCREEN_UV, VERTEX.z, INV_PROJECTION_MATRIX, UV2.y, live_clearance);
        vec2 slope = 2.0 * volume.gb - 1.0;
        NORMAL = normalize(sheet_frame * vec3(slope, sqrt(max(0.015, 1.0 - dot(slope, slope)))));
        float open = volume.a;
        float core = smoothstep(0.14, 0.84, volume.r) * (1.0 - open);
        float collar = use_spray_history ? (1.0 - smoothstep(0.10, 1.35, live_clearance)) * smoothstep(0.15, 0.72, volume.r) : 0.0;
        ALBEDO = mix(vec3(0.96, 0.98, 0.99), vec3(0.62, 0.75, 0.78), core);
        ALBEDO = mix(ALBEDO, vec3(0.42, 0.65, 0.66), 0.30 * collar);
        vec3 fill = foam_sky_fill(0.34 + 0.30 * open);
        float hemi = mix(0.68, 1.12, 0.5 + 0.5 * dot(NORMAL, sky_up));
        float root_ao = use_spray_history ? mix(0.76, 1.0, smoothstep(0.0, 2.0, live_clearance)) : 1.0;
        EMISSION = ALBEDO * fill * mix(0.34, 1.08, open) * hemi * root_ao;
        positive_light = vec4(open, volume.r, 0.0, 0.0);
        negative_light = vec4(0.0);
    } else {
        ALPHA = airborne_surface(SCREEN_UV, FRAGCOORD.xyz, VERTEX, VIEW, INV_PROJECTION_MATRIX, INV_VIEW_MATRIX,
            VIEW_MATRIX, PROJECTION_MATRIX, UV2.x, UV2.y, sheet, mist, live_clearance, depth);
        if (water_sheet()) NORMAL = relit_spray_normal(sheet.normal);
        else if (lane == SURGE_RIM_DROP) NORMAL = rim_drop_normal();
        positive_light = vec4(sheet.positive, mist_lane() ? mist.direct : (lane == SURGE_RIM_DROP ? 1.0 : sheet.wet_core));
        negative_light = vec4(sheet.negative, mist.weight);
        ALBEDO = spray_albedo(sheet, live_clearance);
        if (lane == SURGE_FOAM_CARD) {
            vec4 lace = foam_card_lace(UV, UV2.x);
            ALPHA *= lace.a;
            ALBEDO *= mix(vec3(0.68), vec3(1.0), lace.rgb);
        }
        float aeration = water_sheet() ? mix(0.40, 0.68, sheet.density) * (1.0 - 0.45 * sheet.wet_core) : 0.48;
        EMISSION = ALBEDO * foam_sky_fill(aeration) * airborne_sky(sheet, mist.sky, NORMAL, sky_up);
    }
    if (ALPHA < MIN_SPRAY_ALPHA) discard;
#ifdef COASTAL_HALF_PASS
    DEPTH = depth;
#endif
}

vec3 scattered_spray_light(vec3 normal, vec3 view_dir, vec3 light_dir, float alpha, bool directional, mat3 view_axes) {
    vec3 direction = transpose(sheet_frame) * light_dir;
    vec3 response = mix(negative_light.xyz, positive_light.xyz, step(vec3(0.0), direction));
    float scatter = dot(direction * direction, response);
    if (water_sheet()) {
        float surface_light = max(0.0, dot(normal, light_dir) + COLUMN_DIFFUSE_WRAP);
        float planar_light = max(0.0, direction.z + COLUMN_DIFFUSE_WRAP);
        scatter *= 1.0 + COLUMN_RELIEF_WEIGHT * (surface_light - planar_light) / (1.0 + COLUMN_DIFFUSE_WRAP);
    }
    float back = max(0.0, -dot(view_dir, light_dir));
    float back2 = back * back;
    float thin = 1.0 - 0.62 * alpha;
    float transmission = (0.24 * back2 + 0.58 * back2 * back2 * back) * thin;
    float soft_scatter = min(1.55, scatter + 0.64 * transmission);
    if (mist_lane() && negative_light.w > 0.0 && directional
            && dot(normalize(light_dir), view_axes * spray_mist_light_direction) > MIST_KEY_DIRECTION_MATCH) {
        soft_scatter = mix(soft_scatter, positive_light.w, negative_light.w);
    }
    vec3 shading = vec3(soft_scatter);
    if ((water_sheet() || lane == SURGE_RIM_DROP) && positive_light.w > 0.0)
        shading += wet_spray_light(normal, view_dir, light_dir, positive_light.w, transmission);
    return shading;
}

void light() {
    vec3 shading;
    if (lane == SURGE_WATER_BODY) {
        shading = breaker_light(NORMAL, VIEW, LIGHT, positive_light.w);
        vec3 axis = transpose(sheet_frame) * LIGHT;
        float scatter = dot(axis * axis, mix(negative_light.rgb, positive_light.rgb, step(vec3(0.0), axis)));
        shading = mix(shading, vec3(scatter), 0.64 * positive_light.w);
        SPECULAR_LIGHT += LIGHT_COLOR * ATTENUATION * breaker_reflection(NORMAL, VIEW, LIGHT, positive_light.w);
    } else if (is_cliff_spume()) shading = cliff_spume_light(NORMAL, VIEW, LIGHT, positive_light.x, positive_light.y);
    else shading = scattered_spray_light(NORMAL, VIEW, LIGHT, ALPHA, LIGHT_IS_DIRECTIONAL, mat3(VIEW_MATRIX));
    DIFFUSE_LIGHT += LIGHT_COLOR * ATTENUATION * shading / PI;
}
