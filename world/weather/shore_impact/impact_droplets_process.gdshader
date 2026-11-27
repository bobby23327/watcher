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

struct Droplet {
    float diameter;
    float drag;
    float lift;
    float lifetime;
    float family;
};

const float BEAD = 0.0;
const float LIGAMENT = 0.5;
const float SPINDRIFT = 1.0;
const float MIN_BURST_SHARE = 0.20;

// Driving head sets the launch speed; the recorded impact energy sets how much water breaks apart.
float breaking_strength(vec4 hit) {
    return sqrt(smoothstep(0.26, 3.9, hit.w) * smoothstep(0.10, 0.91, hit.z));
}

Droplet droplet_properties(float strength, vec4 sample_value) {
    float size = sample_value.w;
    float life = mix(0.36, 1.28, strength) * mix(0.78, 1.12, size);
    if (sample_value.y < 0.30 * strength) {
        return Droplet(mix(0.007, 0.016, size), mix(8.4, 5.4, size), mix(1.10, 1.54, sample_value.z),
            life * 1.32, SPINDRIFT);
    }
    if (sample_value.y > 1.0 - 0.40 * strength) {
        return Droplet(mix(0.016, 0.034, size), mix(2.9, 1.55, size), mix(0.87, 1.42, sample_value.z),
            life, LIGAMENT);
    }
    return Droplet(mix(0.010, 0.018 + 0.010 * strength, size), mix(3.4, 1.85, size),
        mix(0.53, 1.17, sample_value.z), life * 0.84, BEAD);
}

void eject_parcel(vec4 contact, vec2 cell, vec2 outward, float elapsed, vec4 random, Droplet drop, float opacity,
        inout mat4 pose, inout vec4 state, inout vec4 appearance) {
    vec2 tangent = vec2(outward.y, -outward.x);
    float side = 2.0 * random.x - 1.0;
    float impulse = sqrt(GRAVITY_MPS2 * contact.w);
    float fan = drop.family == LIGAMENT ? 0.56 : 0.89;
    vec2 kick = outward * mix(0.52, 1.02, random.w) + tangent * (side * fan);
    float height = mix(0.08, 0.40, random.z) * contact.w;
    vec2 start = cell + outward * (0.13 + 0.27 * height) + tangent * (side * (0.18 + 0.28 * contact.w));
    vec3 origin = vec3(start.x, contact.y + tide_m + height, start.y);
    vec3 launch = impulse * vec3(kick.x, drop.lift, kick.y);
    vec2 wind = wind_at_rock(cell, outward);
    vec3 terminal = vec3(wind.x, -GRAVITY_MPS2 / drop.drag, wind.y);
    float decay = exp(-drop.drag * elapsed);
    pose[3].xyz = origin + terminal * elapsed + (launch - terminal) * ((1.0 - decay) / drop.drag);
    state = vec4(mix(terminal, launch, decay), drop.diameter);
    float wet = smoothstep(0.004, 0.085, pose[3].y - contact.y - tide_m);
    float breakup = smoothstep(0.12, 0.66, elapsed / drop.lifetime);
    appearance = vec4(random.x, breakup, drop.family, opacity * wet);
}

void sample_strike(int index, int entry, vec4 strike, inout mat4 pose, inout vec4 state, inout vec4 appearance) {
    ivec2 cell = ivec2(floor(strike.xy + float(SPRAY_FIELD_SIDE) * 0.5));
    int slot = int(strike.z) - 1;
    vec4 hit = texelFetch(coastal_spray_history, spray_record_pixel(cell, slot, 0), 0);
    if (hit.x != strike.w || hit.z <= 0.0 || hit.w <= 0.0) return;
    float strength = breaking_strength(hit);
    int parcel = index % drops_per_crest;
    if (float(parcel) >= ceil(float(drops_per_crest) * mix(MIN_BURST_SHARE, 1.0, strength))) return;
    float range_m = distance(vec3(strike.x, hit.y + tide_m, strike.y), coastal_eye);
    float weight = 1.0 - smoothstep(FINE_JET_RANGE_M.x, FINE_JET_RANGE_M.y, range_m);
    if (weight <= 0.0) return;
    vec4 group = texelFetch(coastal_spray_history, spray_alignment_pixel(cell, slot), 0);
    vec4 selection = texelFetch(crest_selection, ivec2(entry, 1), 0);
    bool aligned = dot(group.xy, group.xy) > 0.5;
    float seed = aligned ? fract(group.w) : spray_seed(cell, hit.x);
    vec4 random = random_parcel(parcel, cell, hit.x);
    Droplet drop = droplet_properties(strength, random);
    float release = surge_delay(SURGE_LEAD, SURGE_CROWN, seed) + mix(0.10, 0.46, strength) * random.z * random.z;
    float age = impact_clock - (aligned ? group.z : hit.x) - release;
    if (age <= 0.0 || age >= drop.lifetime) return;
    weight *= smoothstep(0.0, 1.0, selection.z) * spray_activity;
    weight *= smoothstep(0.0, 0.035, age) * (1.0 - smoothstep(0.60, 1.0, age / drop.lifetime));
    eject_parcel(hit, strike.xy, aligned ? group.xy : selection.xy, age, random, drop, weight, pose, state, appearance);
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