#[compute]
#version 450
layout(local_size_x = 64) in;
layout(set = 0, binding = 0, rgba32f) uniform image2D particles;
layout(set = 0, binding = 1, rgba32f) uniform image2D trails;

const uint BEADS = 1536u;
const uint STRIPS = 4096u;
const ivec2 BINS = ivec2(48, 32);
const ivec2 FILM = ivec2(48, 28);
const float FIXED = 65536.0;
const float VOLUME_SCALE = 1.0e12;
const float RELEASE_RADIUS = 0.0074;
const float SMALLEST_RADIUS = 0.00075;
const float STRIP_SPACING = 0.012;
const float STRIP_LIFE = 3.8;
const int IMPACT_ROW = 4;
// Radii are fractions of the viewport height. The soft fringe fits inside this footprint.
const vec2 BASE_IMPACT_RADIUS_RANGE = vec2(0.025, 0.060);
const float LARGE_IMPACT_EXTRA_RADIUS = 0.010;
const vec2 IMPACT_DURATION_RANGE = vec2(0.18, 0.55);
const float TAU = 6.28318530718;

layout(set = 0, binding = 2, std430) buffer SpatialIndex {
    uint bead_heads[1536], strip_heads[1536], bead_next[1536], strip_next[4096];
    uint target[1536], gained_volume[1536], consumed[1536], incoming_pulse[4096];
    uint strip_cursor, active_count, previous_count, visible_impact_until;
};
layout(set = 0, binding = 3, std430) buffer FilmSources { int deposits[]; };
layout(push_constant, std430) uniform Step {
    int stage; uint tick; float dt; float time;
    float rain; float aspect; float wind_x; float wind_y;
} step_data;

vec4 bead(uint id, int row) { return imageLoad(particles, ivec2(int(id), row)); }
vec4 strip(uint id, int row) { return imageLoad(trails, ivec2(int(id), row)); }
void set_bead(uint id, int row, vec4 v) { imageStore(particles, ivec2(int(id), row), v); }
void set_strip(uint id, int row, vec4 v) { imageStore(trails, ivec2(int(id), row), v); }
vec2 metric(vec2 uv) { return uv * vec2(step_data.aspect, 1.0); }
ivec2 bin_uv(vec2 uv) { return clamp(ivec2(floor(uv * vec2(BINS))), ivec2(0), BINS - 1); }
int bin_id(ivec2 p) { return p.y * BINS.x + p.x; }

uint hash32(uint x) {
    x ^= x >> 16u; x *= 0x7feb352du;
    x ^= x >> 15u; x *= 0x846ca68bu;
    return x ^ (x >> 16u);
}

float random_lane(uint seed, uint channel) {
    return float(hash32(seed + 0x9e3779b9u * channel) >> 8u) * (1.0 / 16777216.0);
}

void reset_state(uint id) {
    if (id < BEADS) for (int row = 0; row <= IMPACT_ROW; row++) set_bead(id, row, vec4(0));
    for (int row = 0; row < 3; row++) set_strip(id, row, vec4(0));
    if (id < uint(FILM.x * FILM.y)) for (uint c = 0u; c < 4u; c++) deposits[id * 4u + c] = 0;
    if (id == 0u) { strip_cursor = 0u; active_count = 0u; previous_count = 0u; visible_impact_until = 0u; }
}

void clear_bins(uint id) {
    if (id < BEADS) {
        bead_heads[id] = 0u;
        strip_heads[id] = 0u;
        gained_volume[id] = 0u;
        consumed[id] = 0u;
    }
    incoming_pulse[id] = 0u;
    if (id == 0u) { previous_count = active_count; active_count = 0u; }
}

void wet_film(vec2 uv, float amount, vec2 velocity) {
    if (any(lessThan(uv, vec2(0))) || any(greaterThan(uv, vec2(1)))) return;
    vec2 grid = uv * vec2(FILM) - 0.5;
    ivec2 origin = ivec2(floor(grid));
    for (int y = max(0, origin.y - 1); y <= min(FILM.y - 1, origin.y + 2); y++)
    for (int x = max(0, origin.x - 1); x <= min(FILM.x - 1, origin.x + 2); x++) {
        vec2 d = grid - vec2(x, y);
        float water = amount * max(0.0, 1.0 - dot(d * d, vec2(0.40, 0.48)));
        if (water <= 0.0) continue;
        ivec3 impulse = ivec3(round(FIXED * water * vec3(velocity, 1.0)));
        int at = (y * FILM.x + x) * 4;
        atomicAdd(deposits[at], impulse.x);
        atomicAdd(deposits[at + 1], impulse.y);
        atomicAdd(deposits[at + 2], impulse.z);
    }
}

vec2 record_impact(uint id, vec2 uv, float radius, uint seed) {
    // A drop can be absorbed and its slot reused while the old footprint is still clearing.
    if (bead(id, IMPACT_ROW).w > step_data.time) return bead(id, 2).zw;
    float size_factor = smoothstep(0.0046, 0.0080, radius);
    if (uv.y < 0.0 || size_factor <= 0.0) return vec2(0.0);
    float rain_load = smoothstep(0.0, 0.65, step_data.rain);
    float spread = 0.46 * size_factor + 0.32 * rain_load + 0.22 * random_lane(seed, 11u);
    float retention = 0.34 * size_factor + 0.32 * rain_load + 0.34 * random_lane(seed, 12u);
    float footprint = mix(BASE_IMPACT_RADIUS_RANGE.x, BASE_IMPACT_RADIUS_RANGE.y, spread);
    footprint += LARGE_IMPACT_EXTRA_RADIUS * smoothstep(0.5, 1.0, spread);
    float duration = mix(IMPACT_DURATION_RANGE.x, IMPACT_DURATION_RANGE.y, retention);
    float strength = size_factor * (2.0 - size_factor);
    float ends_at = step_data.time + duration;
    set_bead(id, IMPACT_ROW, vec4(uv, strength, ends_at));
    if (strength > 0.001) atomicMax(visible_impact_until, floatBitsToUint(ends_at));
    return vec2(footprint, duration);
}

void try_spawn(uint id) {
    if (step_data.rain <= 0.0) return;
    uint seed = hash32(id + step_data.tick * 0x85ebca6bu);
    float rate = (0.6 + 820.0 * step_data.rain / (1.0 + step_data.rain)) * step_data.aspect / (16.0 / 9.0);
    float free_slots = max(1.0, float(BEADS - min(previous_count, BEADS)));
    if (random_lane(seed, 0u) * free_slots >= rate * step_data.dt) return;
    vec2 uv = vec2(random_lane(seed, 1u), random_lane(seed, 2u));
    float margin = length((uv - 0.5) * vec2(2.16, 1.76));
    if (random_lane(seed, 3u) > mix(0.13, 1.0, smoothstep(0.35, 0.98, margin))) return;
    float size = random_lane(seed, 4u);
    // Most impacts still pin; a fuller middle of the size distribution gives the glass distinct beads before runoff.
    float radius = mix(0.0014, 0.0071, size * size);
    if (random_lane(seed, 5u) < 0.003 + 0.016 * step_data.rain) {
        radius = RELEASE_RADIUS * (1.02 + 0.42 * random_lane(seed, 6u));
        if (random_lane(seed, 7u) < 0.36 && abs(uv.x - 0.5) > 0.225) uv.y = -radius;
    }
    float shape = random_lane(seed, 8u);
    float slant = clamp(step_data.wind_x * 0.016, -0.36, 0.36) + 0.53 * (shape - 0.5);
    set_bead(id, 0, vec4(uv, radius, shape));
    set_bead(id, 1, vec4(0.0, normalize(vec2(slant, 1)), 1.0));
    vec2 impact_profile = record_impact(id, uv, radius, seed);
    // Motion occupies XY. ZW retain the impact radius and duration independently of the moving bead.
    set_bead(id, 2, vec4(0.0, 0.0, impact_profile));
    set_bead(id, 3, vec4(uv, radius, 0));
    wet_film(uv, 0.018 + radius * 17.0, vec2(0, 1.55 / 28.0));
}

float channel_width(float y, float radius, float seed) {
    float phase = TAU * seed;
    return radius * (0.59 + 0.20 * sin(64.0 * y + phase) + 0.085 * sin(154.0 * y - phase));
}

vec2 slide_velocity(vec4 b, inout vec4 motion) {
    float phase = TAU * b.w;
    float mobility = mix(0.28, 2.10, pow(random_lane(floatBitsToUint(b.w), 9u), 1.65));
    float friction = sin(29.0 * b.y + phase) + 0.46 * sin(83.0 * b.y - 2.3 * phase);
    float flow = 15.0 * b.z + 0.035 + 0.04 * friction + step_data.wind_y * 0.0014;
    float target_speed = clamp(flow * mobility, 0.028, 0.48);
    float accel = step_data.dt * (0.11 + 0.34 * mobility);
    motion.x += clamp(target_speed - motion.x, -accel, accel);
    float grain = (31.0 + 22.0 * b.w) * b.y + phase;
    float turn = (0.10 + 0.19 * b.w) * sin(grain + 0.38 * sin(2.7 * grain));
    turn += 0.083 * sin(93.0 * b.y + 2.7 * phase) + clamp(step_data.wind_x * 0.010, -0.32, 0.32);
    motion.y = mix(motion.y, turn, 1.0 - exp(-16.0 * step_data.dt));
    return motion.x * vec2(motion.y, 1.0);
}

// Every moving bead owns one tip slot. Only completed segments enter the shared ring.
void extend_trail(uint id, vec2 previous, vec4 b, bool first) {
    vec4 path = strip(id, 0), shape = strip(id, 1), pulse = strip(id, 2);
    if (first || shape.w != b.w || shape.x + shape.y == 0.0) {
        path = vec4(previous, previous);
        float width = 0.25 * channel_width(previous.y, b.z, b.w);
        shape = vec4(width, 0, step_data.time, b.w);
        pulse = vec4(0, width, 0, 0);
    }
    // Keep the latest fractional segment at the tip as its upstream segments freeze in place.
    if (path.w - path.y >= STRIP_SPACING) {
        uint done = BEADS + atomicAdd(strip_cursor, 1u) % (STRIPS - BEADS);
        float width = channel_width(path.w, b.z, b.w);
        pulse.z = width;
        shape.y = width * (1.0 + pulse.w);
        set_strip(done, 0, path);
        set_strip(done, 1, shape);
        set_strip(done, 2, pulse);
        path.xy = path.zw;
        shape = vec4(width, 0, step_data.time, b.w);
        pulse = vec4(float(done + 1u), width, 0, 0);
    }
    set_strip(id, 0, vec4(path.xy, b.xy));
    set_strip(id, 1, shape);
    set_strip(id, 2, pulse);
}

void move_bead(uint id) {
    vec4 b = bead(id, 0), life = bead(id, 1);
    if (life.w == 0.0) { try_spawn(id); return; }
    vec4 previous = vec4(b.xyz, life.x);
    life.x += step_data.dt;
    float pinned_life = 3.0 + 5.0 * random_lane(floatBitsToUint(b.w), 10u);
    if (step_data.rain <= 0.0 || life.x > pinned_life) b.z -= step_data.dt * 0.0013;
    bool release = life.w == 1.0 && b.z >= RELEASE_RADIUS && life.x >= 0.18;
    if (release) life.w = 2.0;
    if (b.z < SMALLEST_RADIUS) { life.w = 0.0; b.z = 0.0; }
    if (life.w == 2.0) {
        vec4 motion = bead(id, 2);
        vec2 velocity = slide_velocity(b, motion);
        b.xy += velocity / vec2(step_data.aspect, 1.0) * step_data.dt;
        extend_trail(id, previous.xy, b, release);
        wet_film(b.xy, 26.0 * motion.x * step_data.dt * b.z / RELEASE_RADIUS, velocity);
        set_bead(id, 2, motion);
        if (b.y > 1.03 || b.x < -0.03 || b.x > 1.03) { life.w = 0.0; b.z = 0.0; }
    }
    set_bead(id, 0, b);
    set_bead(id, 1, life);
    set_bead(id, 3, previous);
}

bool is_wet(vec4 shape) {
    return shape.x + shape.y > 0.0 && step_data.time - shape.z < STRIP_LIFE;
}

void build_index(uint id) {
    if (id < BEADS && bead(id, 1).w > 0.0) {
        int bin = bin_id(bin_uv(bead(id, 0).xy));
        bead_next[id] = atomicExchange(bead_heads[bin], id + 1u);
        atomicAdd(active_count, 1u);
    }
    if (!is_wet(strip(id, 1))) return;
    vec4 path = strip(id, 0);
    int bin = bin_id(bin_uv(0.5 * (path.xy + path.zw)));
    strip_next[id] = atomicExchange(strip_heads[bin], id + 1u);
}

float swept_distance(vec2 p, vec2 a, vec2 b) {
    vec2 delta = metric(b - a), from = metric(p - a);
    float t = clamp(dot(from, delta) / max(1.0e-12, dot(delta, delta)), 0.0, 1.0);
    return length(from - t * delta);
}

bool outranks(uint id, vec4 life, uint other, vec4 theirs) {
    if (theirs.w != life.w) return theirs.w > life.w;
    if (theirs.x != life.x) return theirs.x > life.x;
    return other < id;
}

void find_collector(uint id, vec4 own, vec4 life, int bin, inout uint best, inout float score) {
    for (uint n = bead_heads[bin]; n != 0u; n = bead_next[n - 1u]) {
        uint other = n - 1u;
        vec4 theirs = bead(other, 1);
        if (id == other || !outranks(id, life, other, theirs)) continue;
        vec4 b = bead(other, 0);
        float d = swept_distance(own.xy, bead(other, 3).xy, b.xy);
        float reach = own.z + b.z;
        if (d > reach) continue;
        float weight = theirs.w + (1.0 - d / reach) * 0.5;
        if (weight > score || (weight == score && n < best)) { best = n; score = weight; }
    }
}

void find_wet_strip(vec4 own, int bin, inout uint best, inout float score) {
    for (uint n = strip_heads[bin]; n != 0u; n = strip_next[n - 1u]) {
        uint seg = n - 1u;
        vec4 path = strip(seg, 0), shape = strip(seg, 1);
        float t = (own.y - path.y) / max(0.000001, path.w - path.y);
        if (t < 0.0 || t > 1.0) continue;
        float width = mix(shape.x, shape.y, t) * (1.0 - smoothstep(0.55, STRIP_LIFE, step_data.time - shape.z));
        float d = abs(own.x - mix(path.x, path.z, t)) * step_data.aspect;
        if (width < 0.0003 || d > width + own.z) continue;
        float weight = 0.5 * (1.0 - d / (own.z + width));
        if (weight > score || (weight == score && BEADS + n < best)) { best = BEADS + n; score = weight; }
    }
}

void choose_target(uint id) {
    vec4 life = bead(id, 1), b = bead(id, 0);
    target[id] = 0u;
    if (life.w == 0.0) return;
    // The largest swept head can end this step just beyond its bead-contact distance.
    float reach = b.z + 0.014 + 0.58 * step_data.dt;
    vec2 uv_reach = vec2(reach / step_data.aspect, reach);
    ivec2 lo = bin_uv(b.xy - uv_reach), hi = bin_uv(b.xy + uv_reach);
    float score = -1.0;
    uint best = 0u;
    for (int y = lo.y; y <= hi.y; y++) for (int x = lo.x; x <= hi.x; x++) {
        int bin = bin_id(ivec2(x, y));
        find_collector(id, b, life, bin, best, score);
        if (life.x == 0.0 && score < 1.0) find_wet_strip(b, bin, best, score);
    }
    target[id] = best;
}

void transfer_bead(uint id) {
    uint hit = target[id];
    if (hit == 0u) return;
    float radius = bead(id, 0).z;
    if (hit <= BEADS) {
        // A middle bead in a contact chain waits for its receiver to survive this step.
        if (target[hit - 1u] != 0u) return;
        atomicAdd(gained_volume[hit - 1u], uint(round(radius * radius * radius * VOLUME_SCALE)));
        if (bead(hit - 1u, 1).w == 2.0)
            atomicAdd(incoming_pulse[hit - 1u], uint(FIXED * min(1.25, radius / 0.006)));
    } else {
        atomicAdd(incoming_pulse[hit - BEADS - 1u], uint(FIXED * min(1.25, radius / 0.006)));
    }
    consumed[id] = 1u;
}

float downstream_fraction(uint id) {
    vec4 path = strip(id, 0);
    // The finite-volume step keeps the transported pulse positive, including on a short last segment.
    float speed = 0.09 + 0.20 * strip(id, 1).w;
    return clamp(speed * step_data.dt / max(STRIP_SPACING, path.w - path.y), 0.0, 1.0);
}

void transport_pulse(uint id) {
    vec4 shape = strip(id, 1);
    if (!is_wet(shape)) return;
    vec4 pulse = strip(id, 2);
    float value = pulse.w * (1.0 - downstream_fraction(id));
    if (pulse.x >= 1.0) {
        uint upstream = uint(pulse.x) - 1u;
        vec4 prior = strip(upstream, 1);
        if (prior.w == shape.w && is_wet(prior)) value += strip(upstream, 2).w * downstream_fraction(upstream);
    }
    if (value > 0.0)
        atomicAdd(incoming_pulse[id], uint(round(FIXED * value * exp(-step_data.dt / 1.65))));
}

void settle_bead(uint id) {
    if (consumed[id] != 0u) {
        set_bead(id, 0, vec4(0));
        set_bead(id, 1, vec4(0));
    } else if (gained_volume[id] != 0u) {
        vec4 b = bead(id, 0);
        b.z = min(0.014, pow(b.z * b.z * b.z + float(gained_volume[id]) / VOLUME_SCALE, 1.0 / 3.0));
        set_bead(id, 0, b);
    }
}

void settle_width(uint id) {
    vec4 shape = strip(id, 1);
    if (!is_wet(shape)) return;
    vec4 pulse = strip(id, 2);
    pulse.w = min(1.35, float(incoming_pulse[id]) / FIXED);
    shape.xy = pulse.yz * (1.0 + pulse.w);
    set_strip(id, 1, shape);
    set_strip(id, 2, pulse);
}

void main() {
    uint id = gl_GlobalInvocationID.x;
    switch (step_data.stage) {
        case 0: reset_state(id); break;
        case 1: clear_bins(id); break;
        case 2: move_bead(id); break;
        case 3: build_index(id); break;
        case 4: choose_target(id); break;
        case 5: if (id < BEADS) transfer_bead(id); transport_pulse(id); break;
        case 6: if (id < BEADS) settle_bead(id); settle_width(id); break;
    }
}
