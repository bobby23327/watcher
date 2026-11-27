shader_type particles;
render_mode disable_velocity, disable_force;

#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"

uniform sampler2D coastal_spray_history : repeat_disable, filter_nearest;
uniform sampler2D crest_selection : repeat_disable, filter_nearest;
uniform sampler2D coastal_wind_field : repeat_disable, filter_linear;
uniform bool has_local_wind = false;
uniform vec2 regional_wind;
uniform vec3 coastal_eye;
uniform int drops_per_crest;
uniform float impact_clock;
uniform float tide_m;
uniform float spray_activity;

const float GRAVITY_MPS2 = 9.81;
const vec2 AIR_DRAG_PER_S = vec2(2.2, 4.6);
const vec2 FINE_JET_DIAMETER_M = vec2(0.008, 0.028);
const vec2 FINE_JET_RANGE_M = vec2(14.0, 30.0);

vec4 random_parcel(int index, ivec2 cell, float birth) {
    uint key = uint(index) * 2246822519u ^ uint(cell.x + SPRAY_FIELD_SIDE * cell.y) ^ uint(birth * 30.0 + 0.5);
    uvec4 bits = uvec4(key) + uvec4(11u, 991u, 7253u, 27239u);
    bits = (bits ^ (bits >> uvec4(16u))) * 2246822519u;
    return vec4((bits ^ (bits >> uvec4(13u))) & uvec4(65535u)) / 65536.0;
}

int selected_crest(int index) {
    int near_slot = index / drops_per_crest;
    int bin = near_slot / CREST_SLOTS_PER_BUCKET;
    ivec2 bucket = crest_bucket(coastal_eye.xz) + ivec2(bin % CREST_VIEW_BUCKETS, bin / CREST_VIEW_BUCKETS) - CREST_VIEW_BUCKETS / 2;
    if (!crest_bucket_in_field(bucket)) return -1;
    return crest_bucket_start(bucket) + near_slot % CREST_SLOTS_PER_BUCKET;
}

vec2 wind_at_rock(vec2 coast, vec2 outward) {
    vec2 wind = regional_wind;
    if (has_local_wind) {
        vec2 location = clamp(coast / float(SPRAY_FIELD_SIDE) + 0.5, vec2(0.0), vec2(1.0));
        wind = textureLod(coastal_wind_field, (8.0 * location + 0.5) / 9.0, 0.0).rg;
    }
    return wind - outward * min(0.0, dot(wind, outward));
}

void eject_parcel(vec4 contact, vec2 cell, vec2 outward, float elapsed, vec4 random, float opacity,
        inout mat4 pose, inout vec4 state, inout vec4 appearance) {
    vec2 tangent = vec2(outward.y, -outward.x);
    float side = 2.0 * random.x - 1.0;
    float impulse = sqrt(GRAVITY_MPS2 * max(0.0, contact.w));
    vec2 kick = outward * mix(0.62, 1.31, random.y) + tangent * (side * 0.68);
    float height = mix(0.12, 0.48, random.z) * contact.w;
    vec2 start = cell + outward * (0.39 + 0.15 * height) + tangent * (side * (0.55 + 0.30 * contact.w));
    vec3 origin = vec3(start.x, contact.y + tide_m + height, start.y);
    vec3 launch = impulse * vec3(kick.x, mix(0.57, 1.51, random.z), kick.y);
    float drag = mix(AIR_DRAG_PER_S.y, AIR_DRAG_PER_S.x, random.w);
    vec2 wind = wind_at_rock(cell, outward);
    vec3 terminal = vec3(wind.x, -GRAVITY_MPS2 / drag, wind.y);
    float decay = exp(-drag * elapsed);
    vec3 velocity = mix(terminal, launch, decay);
    pose[3].xyz = origin + terminal * elapsed + (launch - terminal) * ((1.0 - decay) / drag);
    state = vec4(velocity, mix(FINE_JET_DIAMETER_M.x, FINE_JET_DIAMETER_M.y, random.w * random.w));
    float wet = smoothstep(0.01, 0.22, pose[3].y - contact.y - tide_m);
    appearance = vec4(random.x, random.y, random.z, opacity * wet);
}

void sample_strike(int index, int entry, vec4 strike, inout mat4 pose, inout vec4 state, inout vec4 appearance) {
    ivec2 cell = ivec2(floor(strike.xy + float(SPRAY_FIELD_SIDE) * 0.5));
    int slot = int(strike.z) - 1;
    vec4 hit = texelFetch(coastal_spray_history, spray_record_pixel(cell, slot, 0), 0);
    if (hit.x != strike.w || hit.z <= 0.0) return;
    float range_m = distance(vec3(strike.x, hit.y + tide_m, strike.y), coastal_eye);
    float weight = 1.0 - smoothstep(FINE_JET_RANGE_M.x, FINE_JET_RANGE_M.y, range_m);
    if (weight <= 0.0) return;
    vec4 group = texelFetch(coastal_spray_history, spray_alignment_pixel(cell, slot), 0);
    vec4 selection = texelFetch(crest_selection, ivec2(entry, 1), 0);
    bool aligned = dot(group.xy, group.xy) > 0.5;
    float seed = aligned ? fract(group.w) : spray_seed(cell, hit.x);
    vec4 random = random_parcel(index % drops_per_crest, cell, hit.x);
    // The lead sheet's delay depends only on its strike seed; the short jet leaves the rock on the same impulse.
    float release = surge_delay(SURGE_LEAD, SURGE_CROWN, seed) + mix(0.02, 0.42, random.z * random.z);
    float age = impact_clock - (aligned ? group.z : hit.x) - release;
    float flight = mix(0.64, 1.18, random.w);
    if (age <= 0.0 || age >= flight) return;
    weight *= smoothstep(0.0, 1.0, selection.z) * spray_activity * water_body_energy(hit);
    weight *= smoothstep(0.0, 0.05, age) * (1.0 - smoothstep(0.63, 1.0, age / flight));
    eject_parcel(hit, strike.xy, aligned ? group.xy : selection.xy, age, random, weight, pose, state, appearance);
}

void process() {
    TRANSFORM = mat4(1.0);
    CUSTOM = vec4(0.0);
    COLOR = vec4(0.0);
    int entry = selected_crest(int(INDEX));
    if (entry >= 0) {
        vec4 strike = texelFetch(crest_selection, ivec2(entry, 0), 0);
        if (strike.z >= 1.0) sample_strike(int(INDEX), entry, strike, TRANSFORM, CUSTOM, COLOR);
    }
}