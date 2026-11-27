uniform sampler2D surge_rim : repeat_disable, filter_linear;
uniform float surge_core_depth_m : hint_range(0.0, 1.5) = 1.25;
// Auxiliary views keep their own foam when the primary observer is outside the geometry budget.
uniform vec4 native_crest_observer = vec4(0.0);
uniform sampler2D crest_selection : repeat_disable, filter_nearest;
uniform bool use_crest_selection = false;

struct CrestInput { vec4 custom; vec3 base; vec3 outward; float weight; };

float crest_blend_weight(float progress) { return smoothstep(0.0, 1.0, progress); }

CrestInput crest_input(vec4 custom, mat4 model) {
    int key = int(custom.z + 0.5);
    if (key < SELECTED_CREST_BASE) return CrestInput(custom, model[3].xyz, model[2].xyz, 1.0);
    int slot = key - SELECTED_CREST_BASE;
    int index = slot / CREST_SLOTS_PER_BUCKET;
    vec2 primary = (coast_from_world * vec4(native_crest_observer.xyz, 1.0)).xz;
    ivec2 bucket = crest_bucket(primary) + ivec2(index % CREST_VIEW_BUCKETS, index / CREST_VIEW_BUCKETS) - CREST_VIEW_BUCKETS / 2;
    if (!crest_bucket_in_field(bucket)) return CrestInput(custom, vec3(0.0), vec3(0.0), 0.0);
    ivec2 address = ivec2(crest_bucket_start(bucket) + slot % CREST_SLOTS_PER_BUCKET, 0);
    vec4 record = texelFetch(crest_selection, address, 0);
    if (record.z < 1.0) return CrestInput(custom, vec3(0.0), vec3(0.0), 0.0);
    vec3 blend = texelFetch(crest_selection, address + ivec2(0, 1), 0).xyz;
    vec3 base = (model * vec4(record.x, 0.0, record.y, 1.0)).xyz;
    return CrestInput(vec4(record.xy, float(CREST_INSTANCE_BASE - 1) + record.z, 0.0), base,
        mat3(model) * vec3(blend.x, 0.0, blend.y), crest_blend_weight(blend.z));
}

float crest_core_weight(vec2 cell, int slot, float birth) {
    if (!use_crest_selection) return 1.0;
    ivec2 bucket = crest_bucket(cell);
    if (!crest_bucket_in_field(bucket)) return 0.0;
    int first = crest_bucket_start(bucket);
    vec3 key = vec3(floor(cell), float(slot + 1));
    for (int i = 0; i < CREST_SLOTS_PER_BUCKET; i++) {
        ivec2 address = ivec2(first + i, 0);
        vec4 strike = texelFetch(crest_selection, address, 0);
        if (strike.w == birth && all(equal(floor(strike.xyz), key)))
            return crest_blend_weight(texelFetch(crest_selection, address + ivec2(0, 1), 0).z);
    }
    return 0.0;
}

const int RIM_SPOKES = 8;
const int SHEET_VERTEX_COUNT = 1 + 2 * RIM_SPOKES;
const int BODY_STATIONS = 23;
const int BODY_SECTORS = 24;
const int BODY_VERTICES = 2 + BODY_STATIONS * BODY_SECTORS;
const float INNER_RING_FRACTION = 0.54;
const float SURGE_FLOW_INTERVALS = BAKED_DURATION_S / 0.15;
const vec2 CORE_PARALLAX_RANGE_M = vec2(17.0, 25.0);
const vec2 DISTANT_SHEET_RANGE_M = vec2(65.0, 80.0);
// Parcels cross the projection along its depth. The FLIP silhouette moves less than the visible liquid inside it.
const float FLIP_SILHOUETTE_ADVECTION = 0.65;

// Flow is stored per reference interval. Both frame velocities must cover the same actual time span.
vec2 surge_frame_interval(float progress) {
    float tail = max(0.0, (progress - BURST_END_LIFE) / (1.0 - BURST_END_LIFE));
    float index = progress <= BURST_END_LIFE ? progress * (BURST_LAST_FRAME / BURST_END_LIFE)
        : BURST_LAST_FRAME + 0.5 * (sqrt(1.0 + 8.0 * tail) - 1.0) * (SURGE_LAST_FRAME - BURST_LAST_FRAME);
    float first = min(floor(index), SURGE_LAST_FRAME - 1.0);
    float start = surge_frame_life(first);
    float span = surge_frame_life(first + 1.0) - start;
    return vec2(first + clamp((progress - start) / span, 0.0, 1.0), span * SURGE_FLOW_INTERVALS);
}

// Round each change of velocity in wave time, where late atlas frames span longer intervals.
vec3 surge_pose_rows(float progress) {
    float frame = surge_frame_interval(progress).x;
    float key = round(frame);
    float base = float(surge_variant()) * (SURGE_LAST_FRAME + 1.0);
    if (key <= 0.0 || key >= SURGE_LAST_FRAME) return vec3(base + frame, base + frame, 0.0);
    float center = surge_frame_life(key);
    float before = center - surge_frame_life(key - 1.0);
    float after = surge_frame_life(key + 1.0) - center;
    float radius = 0.5 * min(before, after);
    float t = clamp(0.5 + (progress - center) / (2.0 * radius), 0.0, 1.0);
    if (t <= 0.0 || t >= 1.0) return vec3(base + frame, base + frame, 0.0);
    return vec3(base + key - (1.0 - t) * radius / before, base + key + t * radius / after, t);
}

vec2 surge_cutout_uv(int vertex_id) {
    vec2 center = vec2(0.5, 0.67);
    if (vertex_id == 0) return center;
    int spoke = (vertex_id - 1) % RIM_SPOKES;
    int row = int(surge_variant()) * int(SURGE_LAST_FRAME + 1.0);
    vec2 rim = texelFetch(surge_rim, ivec2(RIM_SPOKES + spoke, row), 0).rg;
    if (surge_side() < 0.0) rim.x = 1.0 - rim.x;
    return mix(center, rim, vertex_id <= RIM_SPOKES ? INNER_RING_FRACTION : 1.0);
}

vec2 surge_uv_fold(vec2 uv, float progress) {
    float phase = seed * TAU + progress * 2.8;
    float warp = sin(PI * progress) * mix(0.011, 0.035, seed);
    return warp * sin(vec2(8.3, 7.2) * uv.yx + vec2(phase, -phase));
}

vec2 baked_lip_uv(float across, float progress) {
    vec3 rows = surge_pose_rows(progress);
    float spoke = clamp(across, 0.0, 1.0) * float(RIM_SPOKES - 1);
    vec2 size = vec2(textureSize(surge_rim, 0));
    vec2 earlier = (vec2(spoke, rows.x) + 0.5) / size;
    vec2 later = (vec2(spoke, rows.y) + 0.5) / size;
    return mix(textureLod(surge_rim, earlier, 0.0).rg, textureLod(surge_rim, later, 0.0).rg, rows.z);
}

vec2 wing_lip_uv(vec2 lip, float progress) {
    // Unfold the baked address back onto the same curved mesh that launched the bead.
    lip -= surge_uv_fold(lip - surge_uv_fold(lip, progress), progress);
    if (surge_side() < 0.0) lip.x = 1.0 - lip.x;
    return lip;
}

vec2 sprite_uv(float frame, vec2 uv, float variant, vec2 atlas_tiles) {
    vec2 tile = vec2(mod(frame, STRIKE_FRAME_GRID.x), floor(frame / STRIKE_FRAME_GRID.x));
    float variants_per_row = atlas_tiles.x / STRIKE_FRAME_GRID.x;
    tile += STRIKE_FRAME_GRID * vec2(mod(variant, variants_per_row), floor(variant / variants_per_row));
    return (tile + clamp(uv, vec2(0.5 / TILE_PIXELS), vec2(1.0 - 0.5 / TILE_PIXELS))) / atlas_tiles;
}

struct AdvectedSprayFrames {
    vec2 earlier;
    vec2 later;
    vec2 root_v;
    vec2 velocity;
    float blend;
};

AdvectedSprayFrames advected_spray_frames(vec2 uv, float variant, vec2 atlas_tiles, sampler2D flow_map, float flow_lod) {
    vec2 interval = lane != SPRAY_COLUMN ? surge_frame_interval(life) : vec2(life * SURGE_LAST_FRAME, 1.0);
    float frame = interval.x;
    float first = floor(frame), fraction = fract(frame);
    float next = min(first + 1.0, SURGE_LAST_FRAME);
    vec2 flow = vec2(0.0), next_flow = vec2(0.0);
    if (flow_lod > 0.0) {
        flow = (texture(flow_map, sprite_uv(first, uv, variant, atlas_tiles)).rg - 0.5) * FLOW_UV_RANGE;
        next_flow = (texture(flow_map, sprite_uv(next, uv, variant, atlas_tiles)).rg - 0.5) * FLOW_UV_RANGE;
    }
    float travel = interval.y * flow_lod * (lane == SPRAY_COLUMN ? FLIP_SILHOUETTE_ADVECTION : 1.0);
    vec2 earlier_uv = uv - fraction * flow * travel;
    vec2 later_uv = uv + (1.0 - fraction) * next_flow * travel;
    // The detail field uses one reference interval for both bakes, independent of flipbook density.
    vec2 flux = mix(flow, next_flow, fraction) * (lane == SPRAY_COLUMN ? SURGE_LAST_FRAME / SURGE_FLOW_INTERVALS : 1.0);
    return AdvectedSprayFrames(sprite_uv(first, earlier_uv, variant, atlas_tiles),
        sprite_uv(next, later_uv, variant, atlas_tiles), vec2(earlier_uv.y, later_uv.y), flux, fraction);
}
