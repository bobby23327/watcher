#[compute]
#version 450
// RDShaderFile imports expand direct includes. Keep the shared wave definitions at this level.
#include "res://world/weather/special/sea_wave_shape.gdshaderinc"
#include "res://world/weather/special/cleanup_set.gdshaderinc"
#include "res://world/weather/special/rogue_wave.gdshaderinc"
#include "res://world/weather/special/rogue_barrier.gdshaderinc"
#include "res://world/weather/special/clapotis.gdshaderinc"
#include "res://world/weather/special/combined_wave_shape.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_surge_fall.gdshaderinc"

layout(local_size_x = 64) in;

struct Cell {
    vec2 position;
    vec2 outward;
    int kind;
    int changed;
    ivec2 neighbors;
};
layout(set = 0, binding = 0, std430) readonly buffer Coast { Cell cells[]; };
layout(set = 0, binding = 1, rgba32f) uniform image2D impacts;
layout(set = 0, binding = 2, r32ui) uniform uimage2D spent;
layout(set = 0, binding = 3, rgba32f) uniform image2D spray_history;
layout(set = 0, binding = 4, r32f) uniform writeonly image2D crest_at_shore;
layout(set = 1, binding = 0) uniform sampler2D fft_atlas;
layout(set = 1, binding = 1) uniform sampler2D shelter;
layout(set = 1, binding = 2) uniform sampler2D bed;
layout(set = 1, binding = 3) uniform sampler2D packets;
layout(set = 1, binding = 4) uniform sampler2D crossing_shelter;
layout(set = 1, binding = 5) uniform sampler2D wave_events;

layout(push_constant, std430) uniform Forcing {
    vec4 coastal_grid;
    vec4 shelter_domain;
    vec2 heading;
    vec2 fft_gains;
    vec2 fft_times;
    vec2 packet_times;
    float clock;
    float special_strength;
    float shelter_blend;
    float sea_rise;
    float choppiness;
    float packet_gain;
    int signed_count;
    float crossing_blend;
    vec4 primary;
    vec4 crossing;
} sea;

const int RETIRED = -1, BEACH = 0, ROCK = 1, PILE = 2, ISOLATED_ROCK = 3;
const float SWELL_DOMAIN_M = 384.0, CHOP_DOMAIN_M = 80.0, PACKET_CELL_M = 2.0;
const float UPSTREAM_PROBE_M = 2.0;
const vec2 CREST_GATE_M = vec2(0.16, 0.48);
const vec2 RISE_BAND_MPS = vec2(0.10, 1.20);
const vec2 SHELTER_CUTOFF = vec2(0.10, 0.35);
const vec2 INCIDENT_AMPLITUDE_M = vec2(0.15, 2.10);
const float SWELL_RATE_TO_HEIGHT_S = 1.15;
const vec2 COOLDOWN_SECONDS = vec2(0.8, 1.5);
const vec2 ROCK_REARM_SECONDS = vec2(0.45, 0.90);
const float REARM_SPEED_MPS = 0.025;
const float MIN_IMPULSE = 0.065;
const vec2 LAP_CREST_M = vec2(0.025, 0.18);
const vec2 LAP_RISE_MPS = vec2(0.025, 0.30);
const vec2 LAP_INCIDENT_M = vec2(0.05, 0.65);
const vec2 LAP_HANDOFF_M = vec2(0.72, 1.35);
const float LAP_MAX_ENERGY = 0.28;
const float MIN_LAP_IMPULSE = 0.020;
const float FACE_PROBE_M = 1.5;
const vec2 INCOMING_FACE_SLOPE = vec2(0.012, 0.085);
// An open face is zero. A preliminary hit stores its launch drive until a substantially larger crest arrives.
const uint BREAKER_CONTACT = 0xffffffffu;
const float TOE_TO_BREAKER_S = 0.22;
const float MATURE_DRIVE_M = 2.20;
const vec2 FRONT_HEIGHT_M = vec2(0.12, 0.65);
const vec2 FRONT_RISE_MPS = vec2(0.08, 0.70);
const vec2 BEACH_PACKET_HEIGHT_M = vec2(0.035, 0.23);
const vec2 BEACH_PACKET_RISE_MPS = vec2(0.045, 0.38);
const float SPILLING_BORE_ENERGY = 0.58;
const float SPRAY_APPROACH_PROBE_M = 4.2;
const float LANDING_JET_HEIGHT_FRACTION = 0.83;
const vec2 SURVEY_DEPTH_M = vec2(-2.0, 48.0);

struct IncomingWave {
    float amplitude_m;
    float incidence;
    float along;
};

// fft_sampling.gdshaderinc stores three padded layers per cascade, then the second snapshot.
vec3 fft_snapshot(vec2 p, float domain, int cascade, int frame) {
    vec2 size = vec2(textureSize(fft_atlas, 0));
    float tile_rows = size.y * 0.25;
    vec2 grid = fract(p / domain) * size.x;
    vec2 uv = (grid + vec2(0.5, 0.5 + tile_rows * float(cascade + frame * 2))) / size;
    return textureLod(fft_atlas, uv, 0.0).xyz;
}

float directional_transmission(vec2 position, sampler2D field, float blend) {
    vec2 uv = (position - sea.shelter_domain.xy) * sea.shelter_domain.zw;
    if (any(lessThan(uv, vec2(0))) || any(greaterThan(uv, vec2(1)))) return 1.0;
    vec2 pair = textureLod(field, uv, 0.0).rg;
    return mix(pair.x, pair.y, blend);
}

float transmission(vec2 position) {
    return directional_transmission(position, shelter, sea.shelter_blend);
}

vec3 peak_orbit(vec4 mode, vec2 source, float offset_seconds) {
    float phase = dot(mode.xy, source) + mode.z - sqrt(9.81 * length(mode.xy)) * offset_seconds;
    vec2 orbit = -normalize(mode.xy) * sin(phase);
    return vec3(orbit.x, cos(phase), orbit.y) * mode.w;
}

vec3 orbit(vec2 source, int frame) {
    vec3 swell = fft_snapshot(source, SWELL_DOMAIN_M, 0, frame) * sea.fft_gains.x;
    vec3 chop = fft_snapshot(source, CHOP_DOMAIN_M, 1, frame) * sea.fft_gains.y;
    if (sea.primary.w > 0.0) {
        float dt = sea.fft_times[frame] - sea.clock;
        swell += peak_orbit(sea.primary, source, dt);
        chop += peak_orbit(sea.crossing, source, dt) * directional_transmission(source, crossing_shelter, sea.crossing_blend);
    }
    vec3 background = swell * transmission(source) + chop;
    int mask = abs(sea.signed_count) & 7;
    if (mask == 0) return background;
    SeaWaveShape wave = special_sea_shape(wave_events, mask, sea.special_strength, source, sea.fft_times[frame]);
    return background * wave.gain + wave.displacement;
}

vec2 height_and_rate(vec2 pair, vec2 times) {
    float dt = max(times.y - times.x, 0.00001);
    float t = clamp((sea.clock - times.x) / dt, 0.0, 1.0);
    return vec2(mix(pair.x, pair.y, t), (pair.y - pair.x) / dt);
}

vec2 packet_surface(vec2 p) {
    vec2 size = vec2(textureSize(packets, 0));
    vec2 grid = p / PACKET_CELL_M + size.x * 0.5;
    if (any(lessThan(grid, vec2(1))) || any(greaterThan(grid, vec2(size.x - 1.0)))) return vec2(0);
    vec2 uv = grid / size;
    vec2 pair = vec2(textureLod(packets, uv, 0.0).r, textureLod(packets, uv + vec2(0, 0.5), 0.0).r);
    return height_and_rate(pair, sea.packet_times) * sea.packet_gain;
}

vec2 coastal_surface(vec2 p, vec2 packet) {
    float t = clamp((sea.clock - sea.fft_times.x) / (sea.fft_times.y - sea.fft_times.x), 0.0, 1.0);
    // A single parcel correction keeps the strike beside the visible displaced FFT crest.
    vec2 source = p - mix(orbit(p, 0).xz, orbit(p, 1).xz, t) * sea.choppiness;
    vec2 pair = vec2(orbit(source, 0).y, orbit(source, 1).y);
    return height_and_rate(pair, sea.fft_times) + packet;
}

vec2 incident_exposure(Cell cell, vec2 upstream, out vec2 direction) {
    bool wrapped = cell.kind == PILE || cell.kind == ISOLATED_ROCK;
    direction = sea.heading;
    float incidence = wrapped ? 1.0 : max(0.0, -dot(cell.outward, sea.heading));
    float exposure = transmission(upstream);
    if (sea.primary.w > 0.0) {
        vec2 across = normalize(sea.crossing.xy);
        float cross_exposure = directional_transmission(cell.position - UPSTREAM_PROBE_M * across, crossing_shelter, sea.crossing_blend);
        float crossing_incidence = cross_exposure * (wrapped ? 1.0 : max(0.0, -dot(cell.outward, across)));
        if (crossing_incidence > incidence * exposure) direction = across;
        incidence = max(incidence * exposure, crossing_incidence);
        exposure = max(exposure, cross_exposure);
        incidence /= max(exposure, 0.0001);
    }
    int mask = abs(sea.signed_count) & 7;
    if (mask != 0) {
        SeaWaveShape local = special_sea_shape(wave_events, mask, sea.special_strength, cell.position, sea.clock);
        // The emitted wave has already crossed its local barrier. A strong rising crest can strike from the reflected side.
        float local_crest = smoothstep(0.10, 0.80, local.displacement.y);
        exposure = max(exposure, local_crest);
        incidence = max(incidence, local_crest);
    }
    return vec2(incidence, exposure);
}

float wind_wave_relief(vec2 p) {
    vec2 samples = vec2(fft_snapshot(p, CHOP_DOMAIN_M, 1, 0).y, fft_snapshot(p, CHOP_DOMAIN_M, 1, 1).y);
    return length(height_and_rate(samples, sea.fft_times) * vec2(1.0, 0.32)) * sea.fft_gains.y;
}

float rock_lap(vec2 surface, float amplitude, float exposure) {
    // Sample the rising face of a short wave, with room for a larger crest to reach its own launch point.
    float crest = smoothstep(LAP_CREST_M.x, LAP_CREST_M.y, surface.x);
    float rise = smoothstep(LAP_RISE_MPS.x, LAP_RISE_MPS.y, surface.y);
    float impulse = smoothstep(LAP_INCIDENT_M.x, LAP_INCIDENT_M.y, amplitude);
    float handoff = 1.0 - smoothstep(LAP_HANDOFF_M.x, LAP_HANDOFF_M.y, amplitude);
    return LAP_MAX_ENERGY * crest * sqrt(rise) * impulse * exposure * handoff;
}

float swell_impulse(Cell cell, vec2 surface, out IncomingWave incoming) {
    vec2 upstream = cell.position - UPSTREAM_PROBE_M * sea.heading;
    vec2 direction;
    vec2 incident = incident_exposure(cell, upstream, direction);
    incoming = IncomingWave(0.0, incident.x, dot(direction, vec2(cell.outward.y, -cell.outward.x)));
    float crest_gate = mix(CREST_GATE_M.x, CREST_GATE_M.y, clamp(sea.fft_gains.x / INCIDENT_AMPLITUDE_M.y, 0.0, 1.0));
    bool rock = cell.kind == ROCK || cell.kind == ISOLATED_ROCK;
    bool crest = surface.x >= crest_gate && surface.y > RISE_BAND_MPS.x;
    if ((!crest && (!rock || surface.x <= LAP_CREST_M.x || surface.y <= LAP_RISE_MPS.x)) || incident.y <= SHELTER_CUTOFF.x) return 0.0;
    vec2 snapshots = vec2(fft_snapshot(upstream, SWELL_DOMAIN_M, 0, 0).y, fft_snapshot(upstream, SWELL_DOMAIN_M, 0, 1).y);
    vec2 wave = height_and_rate(snapshots, sea.fft_times) * sea.fft_gains.x;
    // Height and vertical velocity are in quadrature, so large incoming waves already carry strong energy on the rising face.
    float amplitude = length(wave * vec2(1.0, SWELL_RATE_TO_HEIGHT_S));
    if (sea.primary.w > 0.0) amplitude = length(vec3(amplitude, sea.primary.w, sea.crossing.w));
    if ((abs(sea.signed_count) & 7) != 0)
        amplitude = max(amplitude, length(surface * vec2(1.0, SWELL_RATE_TO_HEIGHT_S)));
    incoming.amplitude_m = amplitude;
    float swell = smoothstep(INCIDENT_AMPLITUDE_M.x, INCIDENT_AMPLITUDE_M.y, amplitude);
    float rise = smoothstep(RISE_BAND_MPS.x, RISE_BAND_MPS.y, surface.y);
    float exposure = incident.x * incident.y * smoothstep(SHELTER_CUTOFF.x, SHELTER_CUTOFF.y, incident.y);
    float normal = crest ? exposure * swell * sqrt(rise) : 0.0;
    if (!rock || normal >= LAP_MAX_ENERGY) return normal;
    if (amplitude >= LAP_HANDOFF_M.y) return normal >= MIN_IMPULSE ? normal : 0.0;
    float coastal_amplitude = length(vec2(amplitude, 0.64 * wind_wave_relief(upstream)));
    float lap = rock_lap(surface, coastal_amplitude, exposure);
    return max(lap, normal * smoothstep(MIN_LAP_IMPULSE, MIN_IMPULSE, normal));
}

float beach_packet_impulse(vec2 surface, vec2 packet) {
    // The published shallow-water packet already contains the exposure and refraction of its own beach.
    float crest = smoothstep(BEACH_PACKET_HEIGHT_M.x, BEACH_PACKET_HEIGHT_M.y, min(packet.x, surface.x));
    float rising = smoothstep(BEACH_PACKET_RISE_MPS.x, BEACH_PACKET_RISE_MPS.y, min(packet.y, surface.y));
    return SPILLING_BORE_ENERGY * crest * rising;
}

float surveyed_depth(vec2 point) {
    vec4 sounding = textureLod(bed, point * sea.coastal_grid.xy + sea.coastal_grid.zw, 0.0);
    return mix(SURVEY_DEPTH_M.x, SURVEY_DEPTH_M.y, sounding.r) + sounding.b * sea.sea_rise;
}

// A refracted or short wave can reach the side of a rock from a different direction than offshore swell.
// Both probes are on its water side. A level lift or a face travelling away supplies no incoming slope.
float rock_face_impulse(Cell cell, vec2 surface, inout IncomingWave incoming, out bool can_share_front) {
    can_share_front = false;
    if (surface.x <= LAP_CREST_M.x || surface.y <= LAP_RISE_MPS.x) return 0.0;
    vec2 tangent = vec2(cell.outward.y, -cell.outward.x);
    vec2 outer = cell.position + cell.outward * FACE_PROBE_M;
    if (transmission(outer) <= SHELTER_CUTOFF.x) return 0.0;
    vec2 left = outer - 0.5 * FACE_PROBE_M * tangent;
    vec2 right = outer + 0.5 * FACE_PROBE_M * tangent;
    if (min(surveyed_depth(left), surveyed_depth(right)) <= 0.0) return 0.0;
    vec2 face = vec2(coastal_surface(left, packet_surface(left)).x, coastal_surface(right, packet_surface(right)).x);
    vec2 slope = vec2(0.5 * (face.x + face.y) - surface.x, face.y - face.x) / FACE_PROBE_M;
    can_share_front = slope.x >= -INCOMING_FACE_SLOPE.x;
    float facing = smoothstep(INCOMING_FACE_SLOPE.x, INCOMING_FACE_SLOPE.y, slope.x);
    if (facing <= 0.0) return 0.0;
    vec2 axis = normalize(slope);
    float rise = smoothstep(LAP_RISE_MPS.x, LAP_RISE_MPS.y, surface.y);
    float crest = smoothstep(LAP_CREST_M.x, LAP_CREST_M.y, surface.x);
    float amplitude = length(surface * vec2(1.0, 0.40));
    incoming = IncomingWave(amplitude, axis.x, -axis.y);
    float strength = mix(LAP_MAX_ENERGY, 0.90, smoothstep(0.45, 2.0, amplitude));
    return strength * facing * axis.x * crest * sqrt(rise);
}

// Borrow the shoulder of a directly incident wave only while both wet toes are rising.
// The immutable wave field is sampled at the neighbor, so a secondary splash cannot start another front.
float front_shoulder(Cell cell, Cell neighbor, vec2 surface, float lifted, out IncomingWave incoming) {
    vec2 there = coastal_surface(neighbor.position, packet_surface(neighbor.position));
    float source = swell_impulse(neighbor, there, incoming);
    if (source <= 0.20) return 0.0;
    float crest = smoothstep(0.20, 0.72, source);
    float span = mix(2.4, 7.5, crest);
    float reach = 1.0 - smoothstep(0.25 * span, span, distance(cell.position, neighbor.position));
    float water_overlap = smoothstep(0.08, 0.55, surface.x / max(0.10, there.x));
    vec2 normal = neighbor.outward, tangent = vec2(normal.y, -normal.x);
    vec2 direction = normalize(-normal * incoming.incidence + tangent * incoming.along);
    incoming.incidence = max(0.0, -dot(cell.outward, direction));
    incoming.along = dot(vec2(cell.outward.y, -cell.outward.x), direction);
    return 0.72 * source * crest * reach * lifted * water_overlap;
}

float rock_impulse(Cell cell, vec2 surface, float energy, inout IncomingWave incoming) {
    if (energy >= 0.85) return energy;
    IncomingWave measured = incoming;
    bool can_share_front;
    float face = rock_face_impulse(cell, surface, measured, can_share_front);
    if (face > energy) { incoming = measured; energy = face; }
    if (!can_share_front || energy >= 0.72 || cell.neighbors.x < 0) return energy;
    float lifted = smoothstep(FRONT_HEIGHT_M.x, FRONT_HEIGHT_M.y, surface.x)
        * smoothstep(FRONT_RISE_MPS.x, FRONT_RISE_MPS.y, surface.y);
    if (lifted <= 0.0) return energy;
    for (int side = 0; side < 2; side++) {
        int at = cell.neighbors[side];
        if (at < 0) continue;
        float shoulder = front_shoulder(cell, cells[at], surface, lifted, measured);
        if (shoulder > energy) { incoming = measured; energy = shoulder; }
    }
    return energy;
}

float cooldown(ivec2 pixel, bool rock) {
    uint salt = uint(pixel.x) * 1597334677u ^ uint(pixel.y) * 3812015801u;
    salt ^= salt >> 16;
    vec2 range_s = rock ? ROCK_REARM_SECONDS : COOLDOWN_SECONDS;
    return mix(range_s.x, range_s.y, float(salt & 65535u) / 65535.0);
}

vec2 launch_conditions(Cell cell, vec2 surface, IncomingWave incoming, float energy) {
    float depth = max(0.0, surveyed_depth(cell.position + cell.outward * SPRAY_APPROACH_PROBE_M));
    float wind_relief = wind_wave_relief(cell.position - UPSTREAM_PROBE_M * sea.heading);
    float amplitude = length(vec2(incoming.amplitude_m, 0.64 * wind_relief));
    float impulse_m = max(surface.x, 0.76 * amplitude) + 0.24 * min(surface.y, 5.0);
    float depth_gain = mix(0.66, 1.12, smoothstep(1.0, 7.5, depth));
    // Retain the incident drive before mapping it to any particular lobe or lifetime.
    return vec2(depth, impulse_m * sqrt(energy) * depth_gain);
}

int available_spray_slot(ivec2 pixel, bool pile) {
    int spume_tail = -1;
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
        vec4 previous = imageLoad(spray_history, spray_record_pixel(pixel, slot, 0));
        float age = sea.clock - previous.x;
        if (previous.z > 0.0 && age < protected_spray_retention(previous, pile)) continue;
        float returned = imageLoad(spray_history, spray_landing_pixel(pixel, slot)).w;
        float linger = max(SURGE_LANDING_RIPPLES_S, landing_mist_duration(surge_scale(previous.w)));
        if (returned > 0.0 && sea.clock >= returned && sea.clock - returned < linger) continue;
        if (previous.z <= 0.0 || pile || age >= cliff_spume_retention(previous)) return slot;
        // A fading plume yields only if all the other slots are occupied.
        if (spume_tail < 0) spume_tail = slot;
    }
    return spume_tail;
}

void preserve_spray(Cell cell, ivec2 pixel, vec4 hit, IncomingWave incoming, vec2 launch) {
    int slot = available_spray_slot(pixel, cell.kind == PILE);
    if (slot < 0) return;
    imageStore(spray_history, spray_record_pixel(pixel, slot, 0), vec4(hit.xyz, launch.y));
    imageStore(spray_history, spray_alignment_pixel(pixel, slot), vec4(0.0));
    imageStore(spray_history, spray_landing_pixel(pixel, slot), vec4(0.0));
    imageStore(spray_history, spray_record_pixel(pixel, slot, 1),
        vec4(incoming.along, incoming.incidence, launch.x, cell.kind == ISOLATED_ROCK ? 1.0 : 0.0));
}

void clear_strikes(ivec2 pixel) {
    imageStore(impacts, pixel, vec4(0));
    imageStore(spent, pixel, uvec4(0));
    imageStore(crest_at_shore, pixel, vec4(0));
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
        imageStore(spray_history, spray_alignment_pixel(pixel, slot), vec4(0.0));
        imageStore(spray_history, spray_landing_pixel(pixel, slot), vec4(0.0));
        for (int band = 0; band < SPRAY_HISTORY_BANDS; band++)
            imageStore(spray_history, spray_record_pixel(pixel, slot, band), vec4(0));
    }
}

float coastal_waterline(vec2 point, float surface_m) {
    if (sea.sea_rise == 0.0) return surface_m;
    vec2 uv = point * sea.coastal_grid.xy + sea.coastal_grid.zw;
    return textureLod(bed, uv, 0.0).b * sea.sea_rise + surface_m;
}

// Height and seaward travel of the part of the returning crown that feeds the splash.
vec2 landing_jet(float jet, float size_y, float progress, float apex, float falling, float scale) {
    float crown = max(0.0, jet - baked_drop_m(progress - apex, size_y) / size_y);
    float height = jet * size_y - surge_drop_m(falling) - 0.12 * size_y * crown * crown * wing_fall(progress);
    float travel = surge_curl_m(crown, progress, scale) + crown * WING_BOW_M + surge_drift_m(falling, scale);
    return vec2(height, travel);
}

void observe_landing(Cell cell, ivec2 pixel, int slot) {
    ivec2 result = spray_landing_pixel(pixel, slot);
    vec4 contact = imageLoad(spray_history, spray_record_pixel(pixel, slot, 0));
    if (max(surge_coverage(contact), water_body_energy(contact)) <= 0.0 || imageLoad(spray_history, result).w > 0.0) return;
    vec4 shore = imageLoad(spray_history, spray_record_pixel(pixel, slot, 1));
    vec4 alignment = imageLoad(spray_history, spray_alignment_pixel(pixel, slot));
    float seed = spray_seed(pixel, contact.x);
    vec2 outward = dot(alignment.xy, alignment.xy) > 0.5 ? alignment.xy : cell.outward;
    int form = surge_form(SprayStrike(contact, shore), seed);
    float scale = surge_scale(contact.w);
    vec2 apex = surge_apex(surge_variant_for(SURGE_LEAD, form, seed));
    float age = sea.clock - contact.x - surge_delay(SURGE_LEAD, form, seed);
    float duration = spray_duration(SURGE_LEAD, contact.z, scale, seed);
    float falling = age - duration * apex.x;
    if (falling <= 0.0 || age >= duration) return;
    float jet = apex.y * LANDING_JET_HEIGHT_FRACTION;
    vec2 offset = landing_jet(jet, surge_bake_size(form, scale, seed).y, age / duration, apex.x, falling, scale);
    vec2 tangent = vec2(outward.y, -outward.x);
    vec2 at = cell.position + outward * offset.y + tangent * clamp(shore.x, -1.0, 1.0) * jet;
    float waterline = coastal_waterline(at, coastal_surface(at, packet_surface(at)).x);
    if (contact.y + offset.x <= waterline) imageStore(spray_history, result, vec4(at.x, waterline, at.y, sea.clock));
}

void strike(Cell cell, ivec2 pixel) {
    vec2 packet = packet_surface(cell.position);
    vec2 surface = coastal_surface(cell.position, packet);
    float waterline = coastal_waterline(cell.position, surface.x);
    bool rock = cell.kind == ROCK || cell.kind == ISOLATED_ROCK;
    if (rock) imageStore(crest_at_shore, pixel, vec4(waterline));
    if (surface.y <= REARM_SPEED_MPS) {
        if (!rock || surface.y <= 0.0) imageStore(spent, pixel, uvec4(0));
        return;
    }
    uint stage = imageLoad(spent, pixel).r;
    if (stage == BREAKER_CONTACT) return;
    vec4 last = imageLoad(impacts, pixel);
    float wait_s = stage != 0u ? TOE_TO_BREAKER_S : cooldown(pixel, rock);
    if (last.b > 0.0 && sea.clock - last.r < wait_s) return;
    IncomingWave incoming;
    float energy = swell_impulse(cell, surface, incoming);
    if (cell.kind == ROCK) energy = rock_impulse(cell, surface, energy, incoming);
    if (cell.kind == BEACH) energy = max(energy, beach_packet_impulse(surface, packet));
    if (energy < (rock ? MIN_LAP_IMPULSE : MIN_IMPULSE)) return;
    vec2 launch = cell.kind == BEACH ? vec2(0.0) : launch_conditions(cell, surface, incoming, energy);
    bool maturing = stage != 0u;
    if (maturing && (energy < 0.28 || launch.y < max(1.15, 1.65 * uintBitsToFloat(stage)))) return;
    int surface_kind = cell.kind == ISOLATED_ROCK ? ROCK : cell.kind;
    vec4 hit = vec4(sea.clock, waterline, energy, float(surface_kind));
    imageStore(impacts, pixel, hit);
    if (cell.kind != BEACH) preserve_spray(cell, pixel, hit, incoming, launch);
    bool breaking = !rock || maturing || (launch.y >= MATURE_DRIVE_M && energy >= 0.45);
    imageStore(spent, pixel, uvec4(breaking ? BREAKER_CONTACT : floatBitsToUint(launch.y)));
}

void main() {
    int index = int(gl_GlobalInvocationID.x);
    if (index >= (abs(sea.signed_count) >> 3)) return;
    Cell cell = cells[index];
    ivec2 pixel = ivec2(floor(cell.position + vec2(imageSize(impacts)) * 0.5));
    if (sea.signed_count < 0 && cell.changed != 0) clear_strikes(pixel);
    if (cell.kind != RETIRED) strike(cell, pixel);
    if (cell.kind == ROCK || cell.kind == ISOLATED_ROCK)
        for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) observe_landing(cell, pixel, slot);
}
