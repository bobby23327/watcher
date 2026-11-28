uniform sampler2DArray cliff_spume_volume : repeat_disable, filter_linear_mipmap;
uniform float cliff_spume_opacity : hint_range(0.0, 1.0) = 1.0;

// Separate form keys let the column batch carry a plume without another mesh or interpolator.
const int SPUME_FORM_BASE = 8;
const int SPUME_FORMS = 3;
const int SPUME_FRAMES = 20;
const float SPUME_ROOT_V = 0.95;
const float SPUME_EXTINCTION = 2.6;
const vec2 SPUME_CARD_HEIGHT_M = vec2(7.1, 15.2);

bool is_cliff_spume() { return form >= SPUME_FORM_BASE && form < SPUME_FORM_BASE + SPUME_FORMS; }

int cliff_spume_form(float variation, vec4 shore) {
    float direct = smoothstep(0.48, 0.90, shore.y);
    float deep = smoothstep(1.0, 6.0, shore.z);
    float islet = step(0.5, shore.w);
    float upright = mix(0.15, 0.50, direct * deep) * (1.0 - 0.52 * islet);
    float swept = mix(0.15, 0.73, smoothstep(0.18, 0.82, abs(shore.x)));
    swept = mix(swept, max(swept, 0.46), islet);
    if (variation < upright) return SPUME_FORM_BASE;
    return SPUME_FORM_BASE + (variation > 1.0 - swept * (1.0 - upright * 0.35) ? 2 : 1);
}

float cliff_spume_site_scale(vec4 shore) {
    // A shallow shelf or a small rock divides the approaching water around its sides.
    return mix(0.86, 1.03, smoothstep(0.45, 6.0, shore.z)) * mix(1.0, 0.82, step(0.5, shore.w));
}

float cliff_spume_size() {
    float drive = smoothstep(1.45, 4.75, shore_alignment.y);
    float toe = mix(3.0, SPUME_CARD_HEIGHT_M.x, smoothstep(CLIFF_SPUME_HEIGHT_M.x, 2.85, shore_alignment.y));
    return mix(toe, SPUME_CARD_HEIGHT_M.y, drive) * throw_scale * mix(0.95, 1.07, fract(seed * 7.13));
}

vec3 cliff_spume_base(vec3 origin, vec3 outward) {
    vec3 coast = (coast_from_world * vec4(origin, 1.0)).xyz;
    float birth = coast.y;
    coast.y = spray_water_height(coast.xz);
    float clearance = clamp(0.48 - spray_land_gap(coast), 0.0, 0.75);
    coast.xz += (mat3(coast_from_world) * outward).xz * clearance;
    // Once the jet has atomized its crown no longer bobs with each advancing trough.
    coast.y = mix(coast.y, birth, smoothstep(0.37, 0.76, life));
    return (inverse(coast_from_world) * vec4(coast, 1.0)).xyz;
}

vec3 cliff_spume_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age) {
    float size = cliff_spume_size();
    float tip = clamp((SPUME_ROOT_V - uv.y) / SPUME_ROOT_V, 0.0, 1.0);
    float pivot = 0.38 * size;
    vec3 card = (uv.x - 0.5) * size * frame[0] + pivot * WORLD_UP;
    card += ((SPUME_ROOT_V - uv.y) * size - pivot) * projected_sheet_height(frame) * frame[1];
    // Fine suspended droplets pick up more of the wind than the liquid near the toe.
    vec3 air = seaward_wind(wind, outward);
    air *= min(1.0, 23.0 / max(length(air), 0.01));
    float drift = age - 0.85 * (1.0 - exp(-age / 0.85));
    // A crosswind peels the outer shoulder into a longer veil while the windward water rains out.
    float side = dot(air, frame[0]) / max(length(air), 1.0);
    float downwind = smoothstep(-0.48, 0.48, (uv.x - 0.5) * side);
    float drag = 0.13 + 0.24 * downwind * smoothstep(0.20, 0.75, life);
    card += tip * (air * (drag * drift) + outward * (0.06 * size * smoothstep(0.10, 0.70, life)));
    return card - frame[2] * (0.025 * size * tip);
}

float cliff_spume_root_fade(vec2 uv) {
    float released = smoothstep(0.40, 0.81, life);
    float ribbons = 0.5 + 0.5 * sin(18.0 * uv.x + seed * TAU + 1.4 * sin(9.0 * uv.x + life * 3.0));
    float clear = released * (0.04 + 0.12 * ribbons);
    return 1.0 - smoothstep(0.88 - clear, 0.98 - clear, uv.y);
}

// Each slice contains projected optical depth, two light-facing normal components and sky visibility.
vec4 cliff_spume_sample(vec2 uv) {
    bool mirror = abs(shore_alignment.x) > 0.24 ? shore_alignment.x < 0.0 : fract(seed * 9.71) < 0.5;
    if (mirror) uv.x = 1.0 - uv.x;
    float frame = life * float(SPUME_FRAMES - 1);
    float blend = fract(frame);
    float start = float((form - SPUME_FORM_BASE) * SPUME_FRAMES);
    // Compensate the first part of the ascent between baked samples, anchored at the waterline.
    float tip = clamp((SPUME_ROOT_V - uv.y) / SPUME_ROOT_V, 0.0, 1.0);
    vec2 flow = vec2((uv.x - 0.5) * 0.040, -0.078 * (1.0 - smoothstep(0.10, 0.54, life))) * tip;
    vec4 a = texture(cliff_spume_volume, vec3(uv - blend * flow, start + floor(frame)));
    vec4 b = texture(cliff_spume_volume, vec3(uv + (1.0 - blend) * flow, start + min(floor(frame) + 1.0, float(SPUME_FRAMES - 1))));
    float thickness = mix(a.r, b.r, blend);
    vec3 lighting = mix(a.gba, b.gba, b.r * blend / max(thickness, 0.0001));
    if (mirror) lighting.x = 1.0 - lighting.x;
    return vec4(thickness, lighting);
}

vec3 cliff_spume_light(vec3 normal, vec3 view, vec3 light_dir, float openness, float density) {
    float wrap = clamp(0.56 + 0.51 * dot(normal, light_dir), 0.0, 1.0);
    float core = mix(0.30, 1.05, wrap) * mix(0.54, 1.10, openness);
    float back = max(0.0, -dot(view, light_dir));
    float forward = back * back * back * mix(0.20, 1.10, openness) * (1.0 - 0.60 * density);
    return vec3(core + forward);
}
