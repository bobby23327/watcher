#[compute]
#version 450
#include "res://world/weather/shore_impact/coastal_surge.gdshaderinc"
#include "res://world/weather/shore_impact/coastal_mist_grid.gdshaderinc"

layout(local_size_x = 64) in;

layout(set = 0, binding = 0, rgba32f) uniform readonly image2D spray_history;
layout(set = 0, binding = 1, std430) readonly buffer Cells { vec4 cells[]; };
layout(set = 0, binding = 2, std430) buffer Accumulator { uint density[]; };
layout(set = 0, binding = 3, std430) buffer Tiles { uint tiles[]; };
layout(set = 0, binding = 4) uniform sampler2D coast_wind;
layout(set = 0, binding = 5) uniform sampler2D live_crest;

layout(push_constant, std430) uniform Window {
    vec4 corner_clock;
    vec4 voxel_tide;
    vec4 wind_activity;
    ivec4 grid_count;
} field;

const float CLOUD_DRIFT_LIMIT_M = 41.0;
const int LOCAL_WIND = 1;
const int LIVE_CREST = 2;
const float IMPACT_DRAG_PER_SECOND = 1.9;
const float VEIL_DRAG_PER_SECOND = 0.83;
const float MIN_EXTINCTION_PER_M = 1.0 / MIST_DENSITY_UNITS;
const vec2 IMPACT_DENSITY_PER_M = vec2(0.10, 0.30);
const vec2 VEIL_DENSITY_PER_M = vec2(0.14, 0.43);
const vec3 IMPACT_MIN_RADIUS_M = vec3(0.82, 0.66, 0.82);
const vec2 CREST_RELEASE_AGE_S = vec2(2.8, 6.1);
const vec2 ROLL_AMPLITUDE = vec2(0.22, 0.18);

struct Puff {
    vec3 center;
    float density_m;
    vec3 radii;
    float curl;
    float roll_phase;
};

shared Puff impact;
shared Puff veil;

vec2 local_wind(vec2 point, vec2 outward) {
    vec2 speed = field.wind_activity.xy;
    if ((int(field.wind_activity.w) & LOCAL_WIND) != 0) {
        vec2 size = vec2(textureSize(coast_wind, 0));
        vec2 uv = clamp(point / float(SPRAY_FIELD_SIDE) + 0.5, 0.0, 1.0);
        speed = textureLod(coast_wind, (uv * (size - 1.0) + 0.5) / size, 0.0).rg;
    }
    return speed - outward * min(0.0, dot(speed, outward));
}

vec2 drift(vec2 launch, vec2 wind, float drag, float age) {
    float impulse = (1.0 - exp(-drag * age)) / drag;
    vec2 travel = launch * impulse + wind * (age - impulse);
    return travel * min(1.0, CLOUD_DRIFT_LIMIT_M / max(length(travel), 0.01));
}

float cloud_envelope(float life, float fall) {
    return smoothstep(0.025, 0.31, life) * (1.0 - smoothstep(fall, 1.0, life));
}

Puff impact_cloud(vec3 origin, vec2 outward, vec2 wind, float age, float life, float energy) {
    vec2 travel = drift(outward * (0.45 + energy), wind * 0.44, IMPACT_DRAG_PER_SECOND, age);
    float loft = 0.37 + 0.81 * sin(life * 3.14159265) * energy;
    vec3 center = vec3(origin.x + travel.x, origin.y + loft, origin.z + travel.y);
    vec3 radii = vec3(1.25, 0.50, 0.68) + vec3(3.75, 1.20, 2.10) * life;
    radii = max(IMPACT_MIN_RADIUS_M, radii * (0.5 * (0.65 + energy)));
    float density_m = mix(IMPACT_DENSITY_PER_M.x, IMPACT_DENSITY_PER_M.y, energy);
    return Puff(center, density_m * smoothstep(0.25, 0.47, energy) * cloud_envelope(life, 0.57), radii, 0.19, life * 4.1);
}

Puff surge_cloud(vec3 origin, vec2 outward, vec2 wind, float age, float life, float scale, float slide) {
    vec2 tangent = vec2(outward.y, -outward.x);
    vec2 launch = outward * mix(1.05, 3.75, scale) + tangent * (slide * 2.1);
    vec2 travel = drift(launch, wind * mix(0.18, 0.46, scale), VEIL_DRAG_PER_SECOND, age);
    float settling = smoothstep(0.08, 0.96, life);
    float loft = mix(0.24, 5.1, scale) * (1.0 - settling);
    vec3 center = vec3(origin.x + travel.x, origin.y + loft, origin.z + travel.y);
    vec3 radii = mix(vec3(3.6, 1.4, 2.1), vec3(18.5, 9.5, 12.4), scale) * mix(0.32, 0.70, life);
    radii.y *= mix(1.0, 0.54, settling);
    float density_m = mix(VEIL_DENSITY_PER_M.x, VEIL_DENSITY_PER_M.y, scale);
    return Puff(center, density_m * cloud_envelope(life, 0.39), radii, mix(0.18, 0.38, scale), life * 3.7 + slide);
}

float live_waterline(vec4 contact, ivec2 pixel, float age) {
    float remembered = contact.y * mix(1.0, 0.24, smoothstep(0.0, 4.5, age));
    if ((int(field.wind_activity.w) & LIVE_CREST) == 0) return remembered + field.voxel_tide.w;
    float crest = texelFetch(live_crest, pixel, 0).r;
    float lift = max(0.0, crest - remembered) * (1.0 - smoothstep(CREST_RELEASE_AGE_S.x, CREST_RELEASE_AGE_S.y, age));
    return field.voxel_tide.w + remembered + lift;
}

void prepare_strike(vec4 cell, int slot) {
    impact.density_m = 0.0;
    veil.density_m = 0.0;
    ivec2 pixel = ivec2(floor(cell.xy + float(SPRAY_FIELD_SIDE) * 0.5));
    vec4 contact = imageLoad(spray_history, spray_record_pixel(pixel, slot, 0));
    float age = field.corner_clock.w - contact.x;
    if (contact.z <= 0.0 || age < 0.0 || age >= spray_retention(contact, false)) return;
    vec2 wind = local_wind(cell.xy, cell.zw);
    // Lift the cloud over a renewed crest at the toe. Its launch height still persists when the surface falls into a trough.
    float waterline = live_waterline(contact, pixel, age);
    vec3 origin = vec3(cell.x, waterline, cell.y);
    float progress = age / spray_duration(SPRAY_MIST, contact.z, 0.0, 0.0);
    if (progress < 1.0) impact = impact_cloud(origin, cell.zw, wind, age, progress, contact.z);
    float coverage = surge_coverage(contact);
    if (coverage <= 0.0) return;
    vec4 shore = imageLoad(spray_history, spray_record_pixel(pixel, slot, 1));
    float seed = spray_seed(pixel, contact.x);
    float scale = surge_scale(contact.w);
    float elapsed = age - surge_delay(SURGE_VEIL, SURGE_CROWN, scale, seed);
    progress = elapsed / spray_duration(SURGE_VEIL, contact.z, scale, seed);
    if (elapsed < 0.0 || progress >= 1.0) return;
    veil = surge_cloud(origin, cell.zw, wind, elapsed, progress, scale, shore.x);
    veil.density_m *= coverage * surge_layer_weight(SURGE_VEIL, SURGE_CROWN, scale, seed);
}

ivec3 address(int index, ivec3 span) {
    return ivec3(index % span.x, (index / span.x) % span.y, index / (span.x * span.y));
}

void mark_tiles(ivec3 low, ivec3 high, ivec3 grid) {
    ivec3 begin = low / MIST_TILE_SIZE;
    ivec3 span = high / MIST_TILE_SIZE - begin + 1;
    ivec3 size = grid / MIST_TILE_SIZE;
    for (int i = int(gl_LocalInvocationIndex); i < span.x * span.y * span.z; i += int(gl_WorkGroupSize.x))
        atomicOr(tiles[mist_grid_index(begin + address(i, span), size)], MIST_CURRENT_TILE);
}

float puff_density(Puff puff, vec3 delta, vec2 outward, vec2 tangent) {
    vec3 local = vec3(dot(delta.xz, tangent), delta.y, dot(delta.xz, outward)) / puff.radii;
    local.z -= puff.curl * local.y;
    vec2 fold = sin(vec2(local.y * 3.4 + local.z, local.x * 3.0 - local.y) + puff.roll_phase);
    local.xz -= ROLL_AMPLITUDE * fold;
    float core = max(0.0, 1.0 - dot(local, local));
    return puff.density_m * core * core;
}

void splat(Puff puff, vec2 outward) {
    puff.density_m *= field.wind_activity.z;
    if (puff.density_m <= MIN_EXTINCTION_PER_M) return;
    vec2 tangent = vec2(outward.y, -outward.x);
    vec2 wide = abs(tangent) * puff.radii.x * (1.0 + ROLL_AMPLITUDE.x)
        + abs(outward) * puff.radii.z * (1.0 + puff.curl + ROLL_AMPLITUDE.y);
    vec3 radius = vec3(wide.x, puff.radii.y, wide.y);
    vec3 center = puff.center - field.corner_clock.xyz;
    vec3 voxel = field.voxel_tide.xyz;
    ivec3 grid = field.grid_count.xyz;
    ivec3 low = max(ivec3(floor((center - radius) / voxel)), ivec3(0));
    ivec3 high = min(ivec3(floor((center + radius) / voxel)), grid - 1);
    if (any(greaterThan(low, high))) return;
    mark_tiles(low, high, grid);
    ivec3 span = high - low + 1;
    for (int i = int(gl_LocalInvocationIndex); i < span.x * span.y * span.z; i += int(gl_WorkGroupSize.x)) {
        ivec3 at = low + address(i, span);
        vec3 delta = (vec3(at) + 0.5) * voxel - center;
        uint packed = uint(round(MIST_DENSITY_UNITS * puff_density(puff, delta, outward, tangent)));
        if (packed > 0u) atomicAdd(density[mist_grid_index(at, grid)], packed);
    }
}

void main() {
    uint index = gl_WorkGroupID.x + gl_WorkGroupID.z * gl_NumWorkGroups.x;
    if (index >= uint(field.grid_count.w)) return;
    vec4 cell = cells[index];
    if (gl_LocalInvocationIndex == 0u) prepare_strike(cell, int(gl_WorkGroupID.y));
    barrier();
    splat(impact, cell.zw);
    splat(veil, cell.zw);
}
