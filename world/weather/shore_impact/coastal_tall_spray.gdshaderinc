uniform sampler2DArray tall_spray_shapes : source_color, repeat_disable, filter_linear_mipmap;
uniform float tall_spray_opacity : hint_range(0.0, 1.0) = 1.0;

// Column-only form keys leave the sheet and crest history formats shared with the older spray.
const int TALL_SPRAY_FORM_BASE = 16;
const int TALL_SPRAY_FORMS = 8;
const float TALL_WATERLINE_V = 0.95;
const vec2 TALL_HEIGHT_M = vec2(4.1, 9.7);
const vec2 TALL_DRIVE_M = vec2(1.1, 4.8);
// Physical width of each fitted tile for a unit height, including its transparent root offset.
const float TALL_SHAPE_ASPECT[8] = {0.649, 1.594, 1.105, 1.072, 0.647, 1.020, 2.439, 1.428};

bool is_tall_spray() { return form >= TALL_SPRAY_FORM_BASE; }

vec2 tall_sheet_size() {
    float driven = smoothstep(TALL_DRIVE_M.x, TALL_DRIVE_M.y, shore_alignment.y);
    float toe = mix(1.85, TALL_HEIGHT_M.x, smoothstep(TALL_SPRAY_HEIGHT_M.x, 2.20, shore_alignment.y));
    float height = mix(toe, TALL_HEIGHT_M.y, driven) * mix(0.95, 1.06, fract(seed * 13.7));
    return vec2(TALL_SHAPE_ASPECT[form - TALL_SPRAY_FORM_BASE] * height, height);
}

// The ordinary FLIP cutout omits the top of its tile. Give the taller silhouettes the whole UV square.
vec2 square_spray_uv(int vertex_id) {
    if (vertex_id == 0) return vec2(0.5);
    int spoke = (vertex_id - 1) % 8;
    float along = float(spoke % 2) * 0.5;
    vec2 rim = spoke < 2 ? vec2(along, 0) : (spoke < 4 ? vec2(1, along) :
        (spoke < 6 ? vec2(1.0 - along, 1) : vec2(0, 1.0 - along)));
    return mix(vec2(0.5), rim, vertex_id <= 8 ? 0.54 : 1.0);
}

float tall_jet_arc(float phase, float apex) {
    float t = (phase - apex) / (phase < apex ? apex : 1.0 - apex);
    return max(0.0, 1.0 - t * t);
}

vec3 tall_jet_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age) {
    vec2 size = tall_sheet_size();
    float height = TALL_WATERLINE_V - uv.y;
    float tip = clamp(height / TALL_WATERLINE_V, 0.0, 1.0);
    float apex = mix(0.40, 0.49, seed) + 0.07 * tip * (uv.x - 0.5);
    float arc = tall_jet_arc(life, apex);
    float spread = mix(0.52, 1.04, smoothstep(0.0, 0.78, life));
    float pivot = 0.31 * size.y * tall_jet_arc(life, mix(0.40, 0.49, seed));
    vec3 right = conformal_sheet_right(frame, outward, uv, TALL_WATERLINE_V, 0.62);
    float dome = 0.22 * min(size.x, size.y) * sheet_dome_arch(uv, TALL_WATERLINE_V);
    vec3 sheet = right * ((uv.x - 0.5) * size.x * spread) + WORLD_UP * pivot + frame[2] * dome;
    sheet += frame[1] * ((height * size.y * arc - pivot) * projected_sheet_height(frame));
    float slip = tip * tip * smoothstep(0.08, 0.86, life);
    return sheet + slip * (outward * (0.14 * size.y) + seaward_wind(wind, outward) * (0.050 * age * age));
}
