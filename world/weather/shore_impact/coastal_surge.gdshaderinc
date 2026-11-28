const int SPRAY_COLUMN = 0;
const int SPRAY_RING = 1;
const int SPRAY_MIST = 2;
const int SPRAY_FIRST_DROP = 3;
const int SURGE_LEAD = 6;
const int SURGE_FLANK = 7;
// Slot eight was the surface apron. Return foam is deposited into the sea's own advected field.
const int SURFACE_RETURN_SLOT = 8;
const int SURGE_VEIL = 9;
const int SPRAY_LANES = 10;
const int SPRAY_HISTORY_SLOTS = 3;
const int SPRAY_HISTORY_BANDS = 2;
const int SPRAY_FIELD_SIDE = 256;
const float SURGE_LANDING_RIPPLES_S = 2.45;
const float IMPACT_MIST_DELAY_S = 0.18;
const float MAX_FLANK_DELAY_S = 0.80;
const int SURGE_WATER_BODY = 10;
const int SURGE_RIM_DROP = 11;
const int SURGE_FOAM_CARD = 12;
const int CREST_INSTANCE_BASE = SPRAY_LANES * SPRAY_HISTORY_SLOTS;
const int SELECTED_CREST_BASE = CREST_INSTANCE_BASE + SPRAY_HISTORY_SLOTS;
const int CREST_BUCKET_M = 32;
const int CREST_VIEW_BUCKETS = 5;
const int CREST_BUCKET_SIDE = SPRAY_FIELD_SIDE / CREST_BUCKET_M;
const int CREST_SLOTS_PER_BUCKET = 4;
const vec2 WATER_BODY_RANGE_M = vec2(40.0, 64.0);
const vec2 RIM_DROP_RANGE_M = vec2(32.0, 40.0);
const vec2 CREST_ENERGY = vec2(0.55, 0.82);
const vec2 CREST_DRIVE_M = vec2(2.0, 3.8);

const int SURGE_CROWN = 0;
const int SURGE_FAN = 1;
const int SURGE_SLANT = 2;
const int SURGE_REEF = 3;
const int SURGE_SPILL = 4;
const vec2 SPRAY_MIST_RANGE_M = vec2(42.0, 60.0);
const vec2 SPRAY_DROP_RANGE_M = vec2(19.0, 30.0);
const vec2 IMPACT_MIST_ENERGY = vec2(0.27, 0.47);
const int FRINGE_SPLASH_COUNT = 3;
const int TALL_SPRAY_PANEL = 4;
const vec2 TALL_SPRAY_DRIVE_M = vec2(1.10, 2.60);
const vec2 TALL_SPRAY_ENERGY = vec2(0.33, 0.78);
const vec2 TALL_SPRAY_DELAY_S = vec2(0.07, 0.22);
const int CLIFF_SPUME_PANEL = 5;
const vec2 CLIFF_SPUME_DRIVE_M = vec2(1.45, 3.00);
const vec2 CLIFF_SPUME_ENERGY = vec2(0.38, 0.80);
const vec2 CLIFF_SPUME_DELAY_S = vec2(0.16, 0.28);
const vec2 CLIFF_SPUME_END_S = vec2(2.88, 4.36);
const vec2 FRINGE_MID_RANGE_M = vec2(43.0, 70.0);
const vec2 FRINGE_NEAR_RANGE_M = vec2(17.0, 32.0);
const float FRINGE_MAX_DELAY_S = 0.46;

struct SprayStrike {
    vec4 contact; // Birth time, launch waterline, normalized energy, launch drive in meters.
    vec4 shore; // Signed alongshore direction, incidence, approach depth, isolated rock.
};

ivec2 crest_bucket(vec2 cell) {
    return ivec2(floor((cell + float(SPRAY_FIELD_SIDE) * 0.5) / float(CREST_BUCKET_M)));
}

int crest_bucket_start(ivec2 bucket) {
    return (bucket.y * CREST_BUCKET_SIDE + bucket.x) * CREST_SLOTS_PER_BUCKET;
}

bool crest_bucket_in_field(ivec2 bucket) {
    return all(greaterThanEqual(bucket, ivec2(0))) && all(lessThan(bucket, ivec2(CREST_BUCKET_SIDE)));
}

ivec2 spray_record_pixel(ivec2 cell, int slot, int band) {
    return cell + ivec2(0, (slot * SPRAY_HISTORY_BANDS + band) * SPRAY_FIELD_SIDE);
}

ivec2 spray_alignment_pixel(ivec2 cell, int slot) {
    return cell + ivec2(0, (SPRAY_HISTORY_SLOTS * SPRAY_HISTORY_BANDS + slot) * SPRAY_FIELD_SIDE);
}

ivec2 spray_landing_pixel(ivec2 cell, int slot) {
    return cell + ivec2(0, (SPRAY_HISTORY_SLOTS * (SPRAY_HISTORY_BANDS + 1) + slot) * SPRAY_FIELD_SIDE);
}

float landing_mist_duration(float scale) { return mix(1.65, 3.10, scale); }

float landing_mist_loft(float scale, float life) {
    float rise = smoothstep(0.0, 0.27, life);
    float settle = 1.0 - smoothstep(0.37, 1.0, life);
    return 0.17 + mix(0.60, 1.30, scale) * rise * settle;
}

vec3 landing_mist_radii(float scale, float life) {
    vec3 radii = mix(vec3(0.90, 0.63, 0.80), vec3(2.10, 1.08, 1.65), scale);
    return radii * mix(vec3(0.80), vec3(2.35, 1.55, 2.20), life);
}

float landing_mist_envelope(float life) {
    return smoothstep(0.0, 0.22, life) * (1.0 - smoothstep(0.42, 1.0, life));
}

float crest_energy(vec4 contact) {
    return smoothstep(CREST_ENERGY.x, CREST_ENERGY.y, contact.z) * smoothstep(CREST_DRIVE_M.x, CREST_DRIVE_M.y, contact.w);
}

float spray_seed(ivec2 cell, float birth) {
    uint bits = uint(cell.x) * 1597334677u ^ uint(cell.y) * 3812015801u ^ uint(birth * 30.0 + 0.5) * 2798796415u;
    bits ^= bits >> 16u;
    bits *= 2246822519u;
    return float((bits ^ (bits >> 13u)) & 65535u) / 65536.0;
}

float surge_coverage(vec4 contact) {
    return smoothstep(0.86, 1.65, contact.w) * smoothstep(0.18, 0.63, contact.z);
}

float water_body_energy(vec4 contact) {
    return smoothstep(0.17, 0.55, contact.z) * smoothstep(0.36, 1.05, contact.w);
}

float surge_scale(float drive_m) {
    const float NORMAL_THROW_DRIVE_M = 2.10;
    float excess = max(drive_m - 0.88, 0.0) / NORMAL_THROW_DRIVE_M;
    return 1.0 - exp(-excess * excess);
}

int surge_form(SprayStrike strike, float seed) {
    if (strike.shore.w > 0.5) return SURGE_REEF;
    if (strike.shore.z < 2.3 || strike.contact.w < 1.30) return SURGE_SPILL;
    if (strike.shore.y < 0.66) return SURGE_SLANT;
    // Even a head-on crest splits or fans out at individual notches along the same rock face.
    float fan_share = mix(0.38, 0.22, smoothstep(0.66, 0.95, strike.shore.y));
    if (strike.contact.w > 2.94 && seed >= fan_share) return SURGE_CROWN;
    return SURGE_FAN;
}

float surge_delay(int part, int form, float seed) {
    if (part == SPRAY_MIST) return IMPACT_MIST_DELAY_S;
    if (part == SURGE_LEAD) return mix(0.035, 0.25, seed);
    if (part == SURGE_FLANK) return mix(0.25, 0.64, fract(seed * 3.7)) + (form == SURGE_REEF ? 0.16 : 0.0);
    return 0.0;
}

float spray_duration(int part, float energy, float scale, float seed) {
    if (part == SPRAY_COLUMN) return mix(0.56, 2.10, energy) * mix(0.81, 1.22, seed);
    if (part == SPRAY_RING) return mix(0.65, 1.15, energy);
    if (part == SPRAY_MIST) return mix(2.10, 3.65, energy);
    if (part < SURGE_LEAD) return mix(0.36, 1.38, energy);
    return mix(1.22, 4.65, scale) * mix(0.78, 1.15, part == SURGE_LEAD ? seed : 1.0 - seed);
}

float fringe_seed(int panel, float base_seed) {
    return fract(base_seed * (17.37 + 9.13 * float(panel)) + float(panel) * 0.618034);
}

float fringe_visibility(int panel, float distance_m, vec4 contact) {
    vec2 range_m = panel == FRINGE_SPLASH_COUNT ? FRINGE_NEAR_RANGE_M : FRINGE_MID_RANGE_M;
    float distance_weight = 1.0 - smoothstep(range_m.x, range_m.y, distance_m);
    vec2 drive_m = panel == 1 ? vec2(0.12, 0.48) : (panel == 2 ? vec2(0.30, 0.85) : vec2(0.52, 1.18));
    return distance_weight * smoothstep(drive_m.x, drive_m.y, contact.w) * smoothstep(0.025, 0.18, contact.z);
}

float fringe_delay(int panel, float seed, float along) {
    float travel = max(0.0, (panel == 1 ? -1.0 : 1.0) * along);
    return (panel == FRINGE_SPLASH_COUNT ? 0.12 : 0.035) + 0.18 * seed + 0.16 * travel;
}

float fringe_duration(int panel, float energy, float seed) {
    float length_s = mix(0.45, 1.62, energy) * mix(0.82, 1.18, seed);
    return panel == FRINGE_SPLASH_COUNT ? 0.76 * length_s : length_s;
}

float tall_spray_seed(float base_seed) {
    return fract(base_seed * 23.71 + 0.381966);
}

float tall_spray_weight(vec4 contact, float seed) {
    float onset = mix(TALL_SPRAY_DRIVE_M.x, 1.65, seed);
    return smoothstep(onset, TALL_SPRAY_DRIVE_M.y, contact.w) * smoothstep(TALL_SPRAY_ENERGY.x, TALL_SPRAY_ENERGY.y, contact.z);
}

float tall_spray_delay(float seed) {
    return mix(TALL_SPRAY_DELAY_S.x, TALL_SPRAY_DELAY_S.y, seed);
}

float tall_spray_duration(vec4 contact, float seed) {
    float power = smoothstep(TALL_SPRAY_DRIVE_M.x, TALL_SPRAY_DRIVE_M.y, contact.w)
        * smoothstep(TALL_SPRAY_ENERGY.x, TALL_SPRAY_ENERGY.y, contact.z);
    return mix(1.40, 2.75, power) * mix(0.90, 1.12, seed);
}

float cliff_spume_power(vec4 contact) {
    return smoothstep(CLIFF_SPUME_DRIVE_M.x, CLIFF_SPUME_DRIVE_M.y, contact.w)
        * smoothstep(CLIFF_SPUME_ENERGY.x, CLIFF_SPUME_ENERGY.y, contact.z);
}

float cliff_spume_weight(vec4 contact, float base_seed) {
    float power = cliff_spume_power(contact);
    return power * mix(mix(0.82, 1.0, base_seed), 1.0, power);
}

float cliff_spume_delay(float base_seed) {
    return mix(CLIFF_SPUME_DELAY_S.x, CLIFF_SPUME_DELAY_S.y, base_seed);
}

float cliff_spume_end(float power) {
    return mix(CLIFF_SPUME_END_S.x, CLIFF_SPUME_END_S.y, power);
}

float cliff_spume_duration(vec4 contact, float base_seed) {
    // Later launches reach the same dissipation time, so a slot need only reserve the actual tail.
    return cliff_spume_end(cliff_spume_power(contact)) - cliff_spume_delay(base_seed);
}

float cliff_spume_retention(vec4 contact) {
    float power = cliff_spume_power(contact);
    return power > 0.0 ? cliff_spume_end(power) : 0.0;
}

float protected_spray_retention(vec4 contact, bool pile) {
    if (pile) return spray_duration(SPRAY_RING, contact.z, 0.0, 0.0);
    float end = spray_duration(SPRAY_COLUMN, contact.z, 0.0, 1.0);
    if (fringe_visibility(1, 0.0, contact) > 0.0)
        end = max(end, FRINGE_MAX_DELAY_S + fringe_duration(1, contact.z, 1.0));
    if (contact.w > TALL_SPRAY_DRIVE_M.x && contact.z > TALL_SPRAY_ENERGY.x)
        end = max(end, TALL_SPRAY_DELAY_S.y + tall_spray_duration(contact, 1.0));
    if (contact.z > IMPACT_MIST_ENERGY.x)
        end = max(end, IMPACT_MIST_DELAY_S + spray_duration(SPRAY_MIST, contact.z, 0.0, 0.0));
    if (surge_coverage(contact) <= 0.0 && water_body_energy(contact) <= 0.0)
        return end;
    float scale = surge_scale(contact.w);
    return max(end, MAX_FLANK_DELAY_S + spray_duration(SURGE_LEAD, contact.z, scale, 1.0));
}

float spray_retention(vec4 contact, bool pile) {
    float protected_end = protected_spray_retention(contact, pile);
    return pile ? protected_end : max(protected_end, cliff_spume_retention(contact));
}

float spray_detail_weight(int part, float meters, float energy) {
    if (part == SPRAY_MIST) return smoothstep(IMPACT_MIST_ENERGY.x, IMPACT_MIST_ENERGY.y, energy) * (1.0 - smoothstep(SPRAY_MIST_RANGE_M.x, SPRAY_MIST_RANGE_M.y, meters));
    if (part >= SPRAY_FIRST_DROP && part < SURGE_LEAD)
        return smoothstep(0.025, 0.28, energy) * (1.0 - smoothstep(SPRAY_DROP_RANGE_M.x, SPRAY_DROP_RANGE_M.y, meters));
    return 1.0;
}

float surge_layer_weight(int part, int form, float scale, float seed) {
    if (part == SURFACE_RETURN_SLOT) return 0.0;
    if (part == SURGE_LEAD) return form == SURGE_SPILL ? 0.31 : 1.0;
    if (part == SURGE_FLANK) {
        if (form == SURGE_SPILL) return 0.0;
        if (form == SURGE_SLANT) return mix(0.06, 0.28, seed);
        return mix(0.36, 0.92, fract(seed * 2.9)) * mix(0.72, 1.0, scale);
    }
    if (part == SURGE_VEIL) return mix(0.23, 0.57, scale);
    return 1.0;
}
