#[compute]
#version 450
// RDShaderFile imports expand direct includes. Keep the shared wave definitions at this level.
#include "res://world/weather/fft_atlas_layout.gdshaderinc"
#include "res://world/weather/special/sea_wave_shape.gdshaderinc"
#include "res://world/weather/special/cleanup_set.gdshaderinc"
#include "res://world/weather/special/rogue_wave.gdshaderinc"
#include "res://world/weather/special/rogue_barrier.gdshaderinc"
#include "res://world/weather/special/clapotis.gdshaderinc"
#include "res://world/weather/special/combined_wave_shape.gdshaderinc"
#include "res://world/weather/shore_backwash_sampling.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_surge_fall.gdshaderinc"

layout(local_size_x = 64) in;

struct Cell {
    vec2 position;
    vec2 outward;
    int kind;
    int wet_site;
    ivec2 neighbors;
};
layout(set = 0, binding = 0, std430) readonly buffer Coast { Cell cells[]; };
layout(set = 0, binding = 1, rgba32f) uniform image2D impacts;
layout(set = 0, binding = 2, r32ui) uniform uimage2D spent;
layout(set = 0, binding = 3, rgba32f) uniform image2D spray_history;
layout(set = 1, binding = 0) uniform sampler2D fft_atlas;
layout(set = 1, binding = 1) uniform sampler2D shelter;
layout(set = 1, binding = 2) uniform sampler2D bed;
layout(set = 1, binding = 3) uniform sampler2D packets;
layout(set = 1, binding = 4) uniform sampler2D crossing_shelter;
layout(set = 1, binding = 5) uniform sampler2D wave_events;
layout(set = 1, binding = 6) uniform sampler2D backwash_field;
layout(set = 1, binding = 7, std140) uniform Backwash {
    vec4 grid;
    vec2 blend_tide;
    vec2 fft_domain_m;
    vec2 fft_detail_domain_m;
    vec2 fft_detail_rms_m;
} backwash;

layout(push_constant, std430) uniform Forcing {
    vec4 coastal_grid;
    vec4 shelter_domain;
    vec2 heading;
    vec2 fft_gains;
    vec2 fft_snapshot_timing;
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
const float CROSS_SEA_GRAVITY_MPS2 = 9.81;
const float PACKET_CELL_M = 2.0;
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
const vec2 ROCK_CONTACT_M = vec2(0.025, 0.080);
const float ROCK_RESPONSE_HEIGHT_M = 1.10;
const float MIN_INCIDENT_COSINE = 0.012;
const float FACE_PROBE_M = 1.5;
const float MIN_FACE_SLOPE = 0.012;
// An open face is zero. A rising rock face packs its first and highest measured elevations.
const uint BREAKER_CONTACT = 0xffffffffu;
const float TOE_TO_CREST_S = 0.17;
const float DISTINCT_CREST_RISE_M = 0.10;
const float DISTINCT_CREST_RATIO = 1.5;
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

vec3 swell_snapshot(vec2 p, int frame) {
    vec2 size = vec2(textureSize(fft_atlas, 0));
    vec2 uv = fft_atlas_uv(p, backwash.fft_domain_m.x, 0.5 * size.y * float(frame), size);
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
    float phase = dot(mode.xy, source) + mode.z - sqrt(CROSS_SEA_GRAVITY_MPS2 * length(mode.xy)) * offset_seconds;
    vec2 orbit = -normalize(mode.xy) * sin(phase);
    return vec3(orbit.x, cos(phase), orbit.y) * mode.w;
}

vec3 orbit(vec2 source, int frame) {
    vec3 swell = swell_snapshot(source, frame) * sea.fft_gains.x;
    vec3 chop = vec3(0.0);
    vec3 gains = fft_short_gains(sea.fft_gains.y, backwash.fft_detail_rms_m);
    if (any(greaterThan(gains, vec3(0.0))))
        chop = fft_wind_snapshot(fft_atlas, source, vec3(backwash.fft_domain_m.y, backwash.fft_detail_domain_m), gains, frame);
    float offset_s = (float(frame) - sea.fft_snapshot_timing.x) * sea.fft_snapshot_timing.y;
    if (sea.primary.w > 0.0) {
        swell += peak_orbit(sea.primary, source, offset_s);
        chop += peak_orbit(sea.crossing, source, offset_s) * directional_transmission(source, crossing_shelter, sea.crossing_blend);
    }
    vec3 background = swell * transmission(source) + chop;
    int mask = abs(sea.signed_count) & 7;
    if (mask == 0) return background;
    SeaWaveShape wave = special_sea_shape(wave_events, mask, sea.special_strength, source, sea.clock + offset_s);
    return background * wave.gain + wave.displacement;
}

vec2 height_and_rate(vec2 pair, vec2 timing) {
    return vec2(mix(pair.x, pair.y, timing.x), (pair.y - pair.x) / timing.y);
}

vec2 packet_surface(vec2 p) {
    vec2 size = vec2(textureSize(packets, 0));
    vec2 grid = p / PACKET_CELL_M + size.x * 0.5;
    if (any(lessThan(grid, vec2(1))) || any(greaterThan(grid, vec2(size.x - 1.0)))) return vec2(0);
    vec2 uv = grid / size;
    vec2 pair = vec2(textureLod(packets, uv, 0.0).r, textureLod(packets, uv + vec2(0, 0.5), 0.0).r);
    float interval = max(sea.packet_times.y - sea.packet_times.x, 0.00001);
    float blend = clamp((sea.clock - sea.packet_times.x) / interval, 0.0, 1.0);
    return height_and_rate(pair, vec2(blend, interval)) * sea.packet_gain;
}

vec2 coastal_surface(vec2 p, vec2 packet) {
    // A single parcel correction keeps the strike beside the visible displaced FFT crest.
    vec2 source = p - mix(orbit(p, 0).xz, orbit(p, 1).xz, sea.fft_snapshot_timing.x) * sea.choppiness;
    vec2 pair = vec2(orbit(source, 0).y, orbit(source, 1).y);
    return height_and_rate(pair, sea.fft_snapshot_timing) + packet;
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
    vec3 gains = fft_short_gains(sea.fft_gains.y, backwash.fft_detail_rms_m);
    if (all(lessThanEqual(gains, vec3(0.0)))) return 0.0;
    vec3 domains = vec3(backwash.fft_domain_m.y, backwash.fft_detail_domain_m);
    vec2 samples = vec2(fft_wind_snapshot(fft_atlas, p, domains, gains, 0).y, fft_wind_snapshot(fft_atlas, p, domains, gains, 1).y);
    return length(height_and_rate(samples, sea.fft_snapshot_timing) * vec2(1.0, 0.32));
}

float swell_impulse(Cell cell, vec2 surface, out IncomingWave incoming) {
    vec2 upstream = cell.position - UPSTREAM_PROBE_M * sea.heading;
    vec2 direction;
    vec2 incident = incident_exposure(cell, upstream, direction);
    incoming = IncomingWave(0.0, incident.x, dot(direction, vec2(cell.outward.y, -cell.outward.x)));
    float crest_gate = mix(CREST_GATE_M.x, CREST_GATE_M.y, clamp(sea.fft_gains.x / INCIDENT_AMPLITUDE_M.y, 0.0, 1.0));
    if (surface.x < crest_gate || surface.y <= RISE_BAND_MPS.x || incident.y <= SHELTER_CUTOFF.x) return 0.0;
    vec2 snapshots = vec2(swell_snapshot(upstream, 0).y, swell_snapshot(upstream, 1).y);
    vec2 wave = height_and_rate(snapshots, sea.fft_snapshot_timing) * sea.fft_gains.x;
    // Height and vertical velocity are in quadrature, so large incoming waves already carry strong energy on the rising face.
    float amplitude = length(wave * vec2(1.0, SWELL_RATE_TO_HEIGHT_S));
    if (sea.primary.w > 0.0) amplitude = length(vec3(amplitude, sea.primary.w, sea.crossing.w));
    if ((abs(sea.signed_count) & 7) != 0)
        amplitude = max(amplitude, length(surface * vec2(1.0, SWELL_RATE_TO_HEIGHT_S)));
    incoming.amplitude_m = amplitude;
    float swell = smoothstep(INCIDENT_AMPLITUDE_M.x, INCIDENT_AMPLITUDE_M.y, amplitude);
    float rise = smoothstep(RISE_BAND_MPS.x, RISE_BAND_MPS.y, surface.y);
    float exposure = incident.x * incident.y * smoothstep(SHELTER_CUTOFF.x, SHELTER_CUTOFF.y, incident.y);
    return exposure * swell * sqrt(rise);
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

bool incident_rock_wave(Cell cell, vec2 background, out IncomingWave incoming) {
    vec2 direction;
    vec2 incident = incident_exposure(cell, cell.position - UPSTREAM_PROBE_M * sea.heading, direction);
    incoming = IncomingWave(0.0, incident.x, dot(direction, vec2(cell.outward.y, -cell.outward.x)));
    return background.x > ROCK_CONTACT_M.x && background.y > 0.0
        && incident.x > MIN_INCIDENT_COSINE && incident.y > SHELTER_CUTOFF.x;
}

// A refracted wave can hit a side wall. Sample its water side to distinguish it from retreat or level runup.
vec2 rock_face_slope(Cell cell, float height, out bool wet) {
    vec2 tangent = vec2(cell.outward.y, -cell.outward.x);
    vec2 outer = cell.position + cell.outward * FACE_PROBE_M;
    vec2 left = outer - 0.5 * FACE_PROBE_M * tangent;
    vec2 right = outer + 0.5 * FACE_PROBE_M * tangent;
    wet = min(surveyed_depth(left), surveyed_depth(right)) > 0.0;
    if (!wet) return vec2(0.0);
    vec2 face = vec2(coastal_surface(left, packet_surface(left)).x, coastal_surface(right, packet_surface(right)).x);
    return vec2(0.5 * (face.x + face.y) - height, face.y - face.x) / FACE_PROBE_M;
}

// Borrow the shoulder of a directly incident wave only while both wet toes are rising.
// The immutable wave field is sampled at the neighbor, so a secondary splash cannot start another front.
bool front_shoulder(Cell cell, Cell neighbor, float height, out IncomingWave incoming) {
    vec2 packet = packet_surface(neighbor.position);
    vec2 there = coastal_surface(neighbor.position, packet);
    if (!incident_rock_wave(neighbor, there - packet, incoming)) return false;
    float span = mix(2.4, 7.5, smoothstep(0.12, 1.4, there.x));
    if (there.y <= 0.0 || height < max(0.12, 0.08 * there.x)
        || distance(cell.position, neighbor.position) >= span) return false;
    vec2 normal = neighbor.outward, tangent = vec2(normal.y, -normal.x);
    vec2 direction = normalize(-normal * incoming.incidence + tangent * incoming.along);
    incoming.incidence = max(0.0, -dot(cell.outward, direction));
    incoming.along = dot(vec2(cell.outward.y, -cell.outward.x), direction);
    return true;
}

bool rock_approach(Cell cell, vec2 surface, vec2 packet, out IncomingWave incoming) {
    if (incident_rock_wave(cell, surface - packet, incoming)) return true;
    bool wet;
    vec2 slope = rock_face_slope(cell, surface.x, wet);
    if (!wet || slope.x < -MIN_FACE_SLOPE) return false;
    if (slope.x > MIN_FACE_SLOPE) {
        vec2 axis = normalize(slope);
        incoming = IncomingWave(0.0, axis.x, -axis.y);
        return true;
    }
    if (cell.kind == ISOLATED_ROCK || surface.x < 0.12) return false;
    for (int side = 0; side < 2; side++) {
        int at = cell.neighbors[side];
        if (at >= 0 && front_shoulder(cell, cells[at], surface.x, incoming)) return true;
    }
    return false;
}

float cooldown(ivec2 pixel, bool rock) {
    uint salt = uint(pixel.x) * 1597334677u ^ uint(pixel.y) * 3812015801u;
    salt ^= salt >> 16;
    vec2 range_s = rock ? ROCK_REARM_SECONDS : COOLDOWN_SECONDS;
    return mix(range_s.x, range_s.y, float(salt & 65535u) / 65535.0);
}

vec2 pile_launch(Cell cell, vec2 surface, IncomingWave incoming, float energy) {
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
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
        imageStore(spray_history, spray_alignment_pixel(pixel, slot), vec4(0.0));
        imageStore(spray_history, spray_landing_pixel(pixel, slot), vec4(0.0));
        for (int band = 0; band < SPRAY_HISTORY_BANDS; band++)
            imageStore(spray_history, spray_record_pixel(pixel, slot, band), vec4(0));
    }
}

float coastal_waterline(vec2 point, float surface_m) {
    if (sea.sea_rise != 0.0) {
        vec2 uv = point * sea.coastal_grid.xy + sea.coastal_grid.zw;
        surface_m += textureLod(bed, uv, 0.0).b * sea.sea_rise;
    }
    if (backwash.grid.x <= 0.0) return surface_m;
    // History stores the launch relative to the tide. The drainage map measures station-local elevations.
    float tide = backwash.blend_tide.y;
    return resolved_backwash_height(backwash_field, backwash.grid, backwash.blend_tide.x, point, surface_m + tide) - tide;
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

void record_rock_contact(Cell cell, ivec2 pixel, float height, IncomingWave incoming) {
    float energy = (1.0 - exp(-height / ROCK_RESPONSE_HEIGHT_M)) * smoothstep(ROCK_CONTACT_M.x, ROCK_CONTACT_M.y, height);
    vec4 hit = vec4(sea.clock, coastal_waterline(cell.position, height), energy, float(ROCK));
    float depth = max(0.0, surveyed_depth(cell.position + cell.outward * SPRAY_APPROACH_PROBE_M));
    imageStore(impacts, pixel, hit);
    preserve_spray(cell, pixel, hit, incoming, vec2(depth, height));
}

IncomingWave toe_direction(Cell cell, ivec2 pixel, float birth) {
    for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) {
        vec4 toe = imageLoad(spray_history, spray_record_pixel(pixel, slot, 0));
        if (toe.z <= 0.0 || toe.x != birth) continue;
        vec2 shore = imageLoad(spray_history, spray_record_pixel(pixel, slot, 1)).xy;
        return IncomingWave(0.0, shore.y, shore.x);
    }
    // A crowded spray history can still register a new hit in the shared surface field.
    vec2 direction;
    vec2 incident = incident_exposure(cell, cell.position - UPSTREAM_PROBE_M * sea.heading, direction);
    return IncomingWave(0.0, incident.x, dot(direction, vec2(cell.outward.y, -cell.outward.x)));
}

void track_rock_crest(Cell cell, ivec2 pixel, vec2 surface, uint stage) {
    vec2 elevations = unpackHalf2x16(stage);
    float peak = max(elevations.y, surface.x);
    if (surface.y > 0.0) {
        if (peak > elevations.y) imageStore(spent, pixel, uvec4(packHalf2x16(vec2(elevations.x, peak))));
        return;
    }
    float birth = imageLoad(impacts, pixel).x;
    if (peak >= max(elevations.x + DISTINCT_CREST_RISE_M, elevations.x * DISTINCT_CREST_RATIO)
        && sea.clock - birth >= TOE_TO_CREST_S)
        record_rock_contact(cell, pixel, peak, toe_direction(cell, pixel, birth));
    imageStore(spent, pixel, uvec4(surface.y < 0.0 || surface.x <= ROCK_CONTACT_M.x ? 0u : BREAKER_CONTACT));
}

void strike_rock(Cell cell, ivec2 pixel, vec2 surface, vec2 packet) {
    uint stage = imageLoad(spent, pixel).r;
    if (stage == BREAKER_CONTACT) {
        if (surface.y < 0.0 || surface.x <= ROCK_CONTACT_M.x) imageStore(spent, pixel, uvec4(0));
        return;
    }
    if (stage != 0u) { track_rock_crest(cell, pixel, surface, stage); return; }
    if (surface.x <= ROCK_CONTACT_M.x || surface.y <= 0.0) return;
    vec4 last = imageLoad(impacts, pixel);
    if (last.z > 0.0 && sea.clock - last.x < cooldown(pixel, true)) return;
    IncomingWave incoming;
    if (!rock_approach(cell, surface, packet, incoming)) return;
    record_rock_contact(cell, pixel, surface.x, incoming);
    imageStore(spent, pixel, uvec4(packHalf2x16(surface.xx)));
}

void strike(Cell cell, ivec2 pixel) {
    vec2 packet = packet_surface(cell.position);
    vec2 surface = coastal_surface(cell.position, packet);
    if (cell.kind == ROCK || cell.kind == ISOLATED_ROCK) { strike_rock(cell, pixel, surface, packet); return; }
    if (surface.y <= REARM_SPEED_MPS) { imageStore(spent, pixel, uvec4(0)); return; }
    if (imageLoad(spent, pixel).r != 0u) return;
    vec4 last = imageLoad(impacts, pixel);
    if (last.z > 0.0 && sea.clock - last.x < cooldown(pixel, false)) return;
    IncomingWave incoming;
    float energy = swell_impulse(cell, surface, incoming);
    if (cell.kind == BEACH) energy = max(energy, beach_packet_impulse(surface, packet));
    if (energy < MIN_IMPULSE) return;
    vec4 hit = vec4(sea.clock, coastal_waterline(cell.position, surface.x), energy, float(cell.kind));
    imageStore(impacts, pixel, hit);
    if (cell.kind == PILE) preserve_spray(cell, pixel, hit, incoming, pile_launch(cell, surface, incoming, energy));
    imageStore(spent, pixel, uvec4(BREAKER_CONTACT));
}

void main() {
    int index = int(gl_GlobalInvocationID.x);
    if (index >= (abs(sea.signed_count) >> 3)) return;
    Cell cell = cells[index];
    ivec2 pixel = ivec2(floor(cell.position + vec2(imageSize(impacts)) * 0.5));
    if (sea.signed_count < 0 && cell.wet_site < 0) clear_strikes(pixel);
    if (cell.kind != RETIRED) strike(cell, pixel);
    if (cell.kind == ROCK || cell.kind == ISOLATED_ROCK)
        for (int slot = 0; slot < SPRAY_HISTORY_SLOTS; slot++) observe_landing(cell, pixel, slot);
}
