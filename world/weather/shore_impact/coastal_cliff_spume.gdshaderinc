uniform sampler2DArray cliff_spume_volume : repeat_disable, filter_linear_mipmap;
uniform float cliff_spume_opacity : hint_range(0.0, 1.0) = 1.0;

// Separate form keys let the column batch carry a plume without another mesh or interpolator.
const int SPUME_FORM_BASE = 8;
const int SPUME_FORMS = 3;
const int SPUME_FRAMES = 20;
const float SPUME_ROOT_V = 0.95;
const float SPUME_EXTINCTION = 2.15;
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

vec3 cliff_spume_offset(vec2 uv, vec3 outward, mat3 frame, vec3 wind, float age) {
    float size = cliff_spume_size();
    float tip = clamp((SPUME_ROOT_V - uv.y) / SPUME_ROOT_V, 0.0, 1.0);
    float pivot = 0.38 * size;
    vec3 right = conformal_sheet_right(frame, outward, uv, SPUME_ROOT_V, 0.48);
    float dome = 0.24 * size * sheet_dome_arch(uv, SPUME_ROOT_V);
    vec3 card = (uv.x - 0.5) * size * right + pivot * WORLD_UP + frame[2] * dome;
    card += ((SPUME_ROOT_V - uv.y) * size - pivot) * projected_sheet_height(frame) * frame[1];
    // Fine suspended droplets pick up more of the wind than the liquid near the toe.
    vec3 air = seaward_wind(wind, outward);
    air *= min(1.0, 23.0 / max(length(air), 0.01));
    float drift = age - 0.85 * (1.0 - exp(-age / 0.85));
    // A crosswind peels the outer shoulder into a longer veil while the windward water rains out.
    float side = dot(air, frame[0]) / max(length(air), 1.0);
    float downwind = smoothstep(-0.48, 0.48, (uv.x - 0.5) * side);
    float drag = 0.13 + 0.24 * downwind * smoothstep(0.20, 0.75, life);
    return card + tip * (air * (drag * drift) + outward * (0.08 * size * smoothstep(0.08, 0.72, life)));
}

float cliff_spume_contour(vec2 uv) {
    float released = smoothstep(0.40, 0.81, life);
    float ribbons = 0.5 + 0.5 * sin(18.0 * uv.x + seed * TAU + 1.4 * sin(9.0 * uv.x + life * 3.0));
    float clear = released * (0.04 + 0.12 * ribbons);
    float attached = 1.0 - smoothstep(0.86 - clear, 0.98 - clear, uv.y);
    float mist = returning_spray_fraction(uv.y);
    return mist > 0.0 ? mix(attached, returning_mist_cover(uv, returning_mist_billows(uv)), mist) : attached;
}

// Each slice contains projected optical depth, two light-facing normal components and sky visibility.
vec4 cliff_spume_sample(vec2 uv, vec3 local_view, float distance_m) {
    vec2 raw_uv = uv;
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
    if (thickness <= 0.002) return vec4(0.0, 0.5, 0.5, 1.0);
    vec3 lighting = mix(a.gba, b.gba, b.r * blend / max(thickness, 0.0001));
    if (mirror) lighting.x = 1.0 - lighting.x;
    // Carve crisp multi-scale turbulent wisps and 3D parallax into the 256 px volume slice.
    vec2 parallax = clamp(vec2(-local_view.x, local_view.y) / max(abs(local_view.z), 0.40), vec2(-0.75), vec2(0.75)) * (0.042 * thickness);
    vec3 macro_coord = vec3((raw_uv + parallax) * vec2(1.85, 1.45), seed * 3.7) + life * vec3(0.05, 0.22, 0.16);
    vec2 macro = texture(spray_billows, macro_coord).rg;
    vec2 wisp = (thickness >= 0.015 && distance_m < 44.0)
        ? texture(spray_billows, macro_coord * 2.55 + vec3(0.31, -0.42 * life, 0.67)).rg
        : macro.gr;
    float fringe = (1.0 - smoothstep(0.12, 0.68, thickness)) * (0.28 + 0.72 * tip);
    float erosion = smoothstep(0.16, 0.80, macro.r * 0.58 + wisp.g * 0.42);
    thickness *= mix(0.84 + 0.30 * macro.g, 0.16 + 1.18 * erosion, fringe);
    vec2 slope = (2.0 * lighting.xy - 1.0) * 0.74
        + (vec2(wisp.r - macro.r, macro.g - wisp.g)) * (0.58 * (1.0 - 0.35 * life))
        + sheet_shell_tilt(raw_uv, SPUME_ROOT_V, 0.68);
    lighting.xy = clamp(0.5 + 0.5 * slope, vec2(0.02), vec2(0.98));
    lighting.z = clamp(lighting.z * mix(0.68, 1.16, macro.r * 0.65 + wisp.r * 0.35), 0.0, 1.0);
    return vec4(thickness, lighting);
}

vec3 cliff_spume_light(vec3 normal, vec3 view, vec3 light_dir, float openness, float density) {
    float wrap = clamp((dot(normal, light_dir) + 0.55) / 1.55, 0.0, 1.0);
    // Beer-Lambert attenuation gives dense cores deeper internal shading while sunlit rims glow.
    float transmittance = exp(-1.55 * density);
    float core = mix(0.22, 0.94, wrap) * mix(0.46, 1.08, openness);
    float back = max(0.0, -dot(view, light_dir));
    float back2 = back * back;
    float forward = (0.20 * back2 + 0.56 * back2 * back2) * mix(0.28, 1.08, openness) * mix(0.30, 1.0, transmittance);
    vec3 core_tint = mix(vec3(0.90, 0.96, 1.02), vec3(1.0), wrap * openness);
    return min(core_tint * core + vec3(forward), vec3(1.48));
}
