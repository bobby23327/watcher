#[compute]
#version 450

layout(local_size_x = 64) in;

struct Cell {
    vec2 position;
    vec2 outward;
    int kind;
    int changed;
};
layout(set = 0, binding = 0, std430) readonly buffer Coast { Cell cells[]; };
layout(set = 0, binding = 1, rgba32f) uniform image2D impacts;
layout(set = 0, binding = 2, r32ui) uniform uimage2D spent;
layout(set = 1, binding = 0) uniform sampler2D fft_atlas;
layout(set = 1, binding = 1) uniform sampler2D shelter;
layout(set = 1, binding = 2) uniform sampler2D bed;
layout(set = 1, binding = 3) uniform sampler2D packets;

layout(push_constant, std430) uniform Forcing {
    vec4 coastal_grid;
    vec4 shelter_domain;
    vec2 heading;
    vec2 fft_gains;
    vec2 fft_times;
    vec2 packet_times;
    float clock;
    float activity;
    float shelter_blend;
    float sea_rise;
    float choppiness;
    float packet_gain;
    int count;
    int resurvey;
} sea;

const int RETIRED = -1, ROCK = 1, PILE = 2, ISOLATED_ROCK = 3;
const float SWELL_DOMAIN_M = 384.0, CHOP_DOMAIN_M = 80.0, PACKET_CELL_M = 2.0;
const float UPSTREAM_PROBE_M = 2.0;
const vec2 CREST_GATE_M = vec2(0.16, 0.48);
const vec2 RISE_BAND_MPS = vec2(0.10, 1.20);
const vec2 SHELTER_CUTOFF = vec2(0.10, 0.35);
const vec2 INCIDENT_AMPLITUDE_M = vec2(0.15, 2.10);
const float SWELL_RATE_TO_HEIGHT_S = 1.15;
const vec2 COOLDOWN_SECONDS = vec2(0.8, 1.5);
const float REARM_SPEED_MPS = 0.025;
const float MIN_IMPULSE = 0.065;

// fft_sampling.gdshaderinc stores three padded layers per cascade, then the second snapshot.
vec3 fft_snapshot(vec2 p, float domain, int cascade, int frame) {
    vec2 size = vec2(textureSize(fft_atlas, 0));
    float tile_rows = size.y * 0.25;
    vec2 grid = fract(p / domain) * size.x;
    vec2 uv = (grid + vec2(0.5, 0.5 + tile_rows * float(cascade + frame * 2))) / size;
    return textureLod(fft_atlas, uv, 0.0).xyz;
}

float transmission(vec2 position) {
    vec2 uv = (position - sea.shelter_domain.xy) * sea.shelter_domain.zw;
    if (any(lessThan(uv, vec2(0))) || any(greaterThan(uv, vec2(1)))) return 1.0;
    vec2 pair = textureLod(shelter, uv, 0.0).rg;
    return mix(pair.x, pair.y, sea.shelter_blend);
}

vec3 orbit(vec2 source, int frame) {
    vec3 swell = fft_snapshot(source, SWELL_DOMAIN_M, 0, frame) * sea.fft_gains.x;
    return swell * transmission(source) + fft_snapshot(source, CHOP_DOMAIN_M, 1, frame) * sea.fft_gains.y;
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

vec2 coastal_surface(vec2 p) {
    float t = clamp((sea.clock - sea.fft_times.x) / (sea.fft_times.y - sea.fft_times.x), 0.0, 1.0);
    // A single parcel correction keeps the strike beside the visible displaced FFT crest.
    vec2 source = p - mix(orbit(p, 0).xz, orbit(p, 1).xz, t) * sea.choppiness;
    vec2 pair = vec2(orbit(source, 0).y, orbit(source, 1).y);
    return height_and_rate(pair, sea.fft_times) + packet_surface(p);
}

float impulse(Cell cell, vec2 surface) {
    bool wrapped = cell.kind == PILE || cell.kind == ISOLATED_ROCK;
    float incidence = wrapped ? 1.0 : max(0.0, -dot(cell.outward, sea.heading));
    vec2 upstream = cell.position - UPSTREAM_PROBE_M * sea.heading;
    float exposure = transmission(upstream);
    float crest_gate = mix(CREST_GATE_M.x, CREST_GATE_M.y, clamp(sea.fft_gains.x / INCIDENT_AMPLITUDE_M.y, 0.0, 1.0));
    if (surface.x < crest_gate || surface.y <= RISE_BAND_MPS.x || exposure <= SHELTER_CUTOFF.x) return 0.0;
    vec2 snapshots = vec2(fft_snapshot(upstream, SWELL_DOMAIN_M, 0, 0).y, fft_snapshot(upstream, SWELL_DOMAIN_M, 0, 1).y);
    vec2 wave = height_and_rate(snapshots, sea.fft_times) * sea.fft_gains.x;
    // Height and vertical velocity are in quadrature, so large incoming waves already carry strong energy on the rising face.
    float amplitude = length(wave * vec2(1.0, SWELL_RATE_TO_HEIGHT_S));
    float swell = smoothstep(INCIDENT_AMPLITUDE_M.x, INCIDENT_AMPLITUDE_M.y, amplitude);
    float rise = smoothstep(RISE_BAND_MPS.x, RISE_BAND_MPS.y, surface.y);
    return sea.activity * incidence * exposure * smoothstep(SHELTER_CUTOFF.x, SHELTER_CUTOFF.y, exposure) * swell * sqrt(rise);
}

float cooldown(ivec2 pixel) {
    uint salt = uint(pixel.x) * 1597334677u ^ uint(pixel.y) * 3812015801u;
    salt ^= salt >> 16;
    return mix(COOLDOWN_SECONDS.x, COOLDOWN_SECONDS.y, float(salt & 65535u) / 65535.0);
}

void strike(Cell cell, ivec2 pixel) {
    vec2 surface = coastal_surface(cell.position);
    if (surface.y <= REARM_SPEED_MPS) {
        imageStore(spent, pixel, uvec4(0));
        return;
    }
    if (imageLoad(spent, pixel).r != 0u) return;
    float energy = impulse(cell, surface);
    vec4 last = imageLoad(impacts, pixel);
    if (energy < MIN_IMPULSE || (last.b > 0.0 && sea.clock - last.r < cooldown(pixel))) return;
    vec2 uv = cell.position * sea.coastal_grid.xy + sea.coastal_grid.zw;
    float waterline = textureLod(bed, uv, 0.0).b * sea.sea_rise + surface.x;
    int surface_kind = cell.kind == ISOLATED_ROCK ? ROCK : cell.kind;
    imageStore(impacts, pixel, vec4(sea.clock, waterline, energy, float(surface_kind)));
    imageStore(spent, pixel, uvec4(1));
}

void main() {
    int index = int(gl_GlobalInvocationID.x);
    if (index >= sea.count) return;
    Cell cell = cells[index];
    ivec2 pixel = ivec2(floor(cell.position + vec2(imageSize(impacts)) * 0.5));
    if (sea.resurvey != 0 && cell.changed != 0) {
        imageStore(impacts, pixel, vec4(0));
        imageStore(spent, pixel, uvec4(0));
    }
    if (cell.kind != RETIRED && sea.activity > 0.0) strike(cell, pixel);
}
