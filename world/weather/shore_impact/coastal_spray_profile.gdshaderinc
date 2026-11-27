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
// Nine samples span 0.045–0.35 s of the 2.25 s bake. The remaining intervals lengthen through the fall.
const float BURST_LAST_FRAME = 8.0;
const float BURST_END_LIFE = (0.35 - 0.045) / 2.25;
const vec2 CORE_PARALLAX_RANGE_M = vec2(17.0, 25.0);
const vec2 DISTANT_SHEET_RANGE_M = vec2(65.0, 80.0);

float surge_frame_life(float frame) {
    if (frame <= BURST_LAST_FRAME) return frame * (BURST_END_LIFE / BURST_LAST_FRAME);
    float tail = (frame - BURST_LAST_FRAME) / (LAST_FRAME - BURST_LAST_FRAME);
    return mix(BURST_END_LIFE, 1.0, tail * (1.0 + tail) * 0.5);
}

// Flow is stored per reference interval. Both frame velocities must cover the same actual time span.
vec2 surge_frame_interval(float progress) {
    float tail = max(0.0, (progress - BURST_END_LIFE) / (1.0 - BURST_END_LIFE));
    float index = progress <= BURST_END_LIFE ? progress * (BURST_LAST_FRAME / BURST_END_LIFE)
        : BURST_LAST_FRAME + 0.5 * (sqrt(1.0 + 8.0 * tail) - 1.0) * (LAST_FRAME - BURST_LAST_FRAME);
    float first = min(floor(index), LAST_FRAME - 1.0);
    float start = surge_frame_life(first);
    float span = surge_frame_life(first + 1.0) - start;
    return vec2(first + clamp((progress - start) / span, 0.0, 1.0), span * LAST_FRAME);
}

float surge_variant() {
    if (lane == SURGE_FLANK) return form == SURGE_REEF && seed < 0.62 ? 5.0 : (seed > 0.77 ? 4.0 : 3.0);
    if (form == SURGE_SPILL) return seed > 0.42 ? 7.0 : 6.0;
    if (form == SURGE_SLANT) return seed < 0.74 ? 4.0 : 1.0;
    if (form == SURGE_REEF) return seed < 0.80 ? 5.0 : 4.0;
    if (form == SURGE_FAN) return seed < 0.76 ? 2.0 : 4.0;
    return step(0.54, seed);
}

vec2 surge_cutout_uv(int vertex_id) {
    vec2 center = vec2(0.5, 0.67);
    if (vertex_id == 0) return center;
    int spoke = (vertex_id - 1) % RIM_SPOKES;
    int row = int(surge_variant()) * int(LAST_FRAME + 1.0);
    vec2 rim = texelFetch(surge_rim, ivec2(RIM_SPOKES + spoke, row), 0).rg;
    if (surge_side() < 0.0) rim.x = 1.0 - rim.x;
    return mix(center, rim, vertex_id <= RIM_SPOKES ? INNER_RING_FRACTION : 1.0);
}

vec2 surge_uv_fold(vec2 uv, float progress) {
    float phase = seed * TAU + progress * 2.8;
    float warp = sin(PI * progress) * mix(0.011, 0.035, seed);
    return warp * sin(vec2(8.3, 7.2) * uv.yx + vec2(phase, -phase));
}

vec2 surge_lip_uv(float across, float progress) {
    float frame = surge_frame_interval(progress).x;
    ivec2 at = ivec2(0, int(surge_variant() * (LAST_FRAME + 1.0)));
    // The lookup is clamped to this variant so the final crest cannot borrow the next shape's anchors.
    vec2 pixel = vec2(clamp(across, 0.0, 1.0) * float(RIM_SPOKES - 1), frame);
    vec2 uv = (vec2(at) + pixel + 0.5) / vec2(textureSize(surge_rim, 0));
    vec2 lip = textureLod(surge_rim, uv, 0.0).rg;
    // Unfold the baked address back onto the same curved mesh that launched the bead.
    lip -= surge_uv_fold(lip - surge_uv_fold(lip, progress), progress);
    if (surge_side() < 0.0) lip.x = 1.0 - lip.x;
    return lip;
}
